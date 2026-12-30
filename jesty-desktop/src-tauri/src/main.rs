#![cfg_attr(not(debug_assertions), windows_subsystem = "windows")]
// The `block` crate's macro probes for `cargo-clippy`, which current rustc does
// not know about; the probe is harmless.
#![allow(unexpected_cfgs)]

use include_dir::{include_dir, Dir};
use serde_json::json;
use std::io::{self, Read};
use std::sync::atomic::{AtomicBool, AtomicU64, Ordering};
use std::sync::OnceLock;
use std::thread;
use tauri::menu::{Menu, MenuItem};
use tauri::tray::{MouseButton, MouseButtonState, TrayIconBuilder, TrayIconEvent};
use tauri::{Manager, RunEvent, WebviewUrl, WebviewWindowBuilder, WindowEvent};
use tauri_plugin_updater::UpdaterExt;
use tiny_http::{Header, Method, Response, Server, StatusCode};

mod audio;
mod discord;
mod media;
mod mini;
mod offline;
mod overlay;
mod power;
mod shortcuts;
mod taskbar;

/// The built Jesty UI is embedded at compile time so release builds do not need
/// any extra files on disk. `npm run build:ui` refreshes it before `tauri build`.
static UI: Dir<'static> = include_dir!("$CARGO_MANIFEST_DIR/ui");

/// A stable loopback origin keeps the webview's localStorage/sessionStorage
/// (chosen server, theme, session) between launches.
const UI_PORT: u16 = 43_117;

// The window loads the UI from this loopback server (WebviewUrl::External), so
// Tauri's `security.csp` is not applied to it; the policy is sent as an HTTP
// header instead. `blob:` is needed because covers are cached as blob: URLs.
const CONTENT_SECURITY_POLICY: &str =
    "default-src 'self'; connect-src 'self' ipc: http://ipc.localhost http: https: blob:; \
     img-src 'self' data: blob: http: https:; media-src 'self' blob: http: https:; \
     style-src 'self' 'unsafe-inline'; script-src 'self'; font-src 'self' data:";

/// Used only when the user has not picked a server yet.
const DEFAULT_SERVER_URL: &str = "http://127.0.0.1:5080";

/// Header carrying the per-launch secret for `/__offline/*` requests.
pub(crate) const OFFLINE_TOKEN_HEADER: &str = "X-Jesty-Offline-Token";
/// Query parameter carrying the same secret for media GETs (`<audio>`, `<img>`)
/// that cannot attach custom request headers.
pub(crate) const OFFLINE_TOKEN_QUERY_PARAM: &str = "jesty_offline_token";

/// A random secret generated once per launch and injected only into the Tauri
/// webview (as `window.__JESTY_OFFLINE_TOKEN__`). It keeps other local processes
/// and localhost tabs from calling the offline file routes unauthenticated.
pub(crate) fn offline_token() -> &'static str {
    static TOKEN: OnceLock<String> = OnceLock::new();
    TOKEN.get_or_init(|| {
        let mut bytes = [0u8; 32];
        getrandom::fill(&mut bytes).expect("failed to generate the offline token");
        let mut token = String::with_capacity(bytes.len() * 2);
        for byte in bytes {
            use std::fmt::Write as _;
            let _ = write!(&mut token, "{byte:02x}");
        }
        token
    })
}

pub(crate) fn default_server_script(native_media: bool, offline_token: &str) -> String {
    // `__JESTY_DESKTOP__` tells the UI it runs inside the desktop shell, where the
    // session must be persisted in localStorage (sessionStorage does not survive
    // closing the window). `__JESTY_NATIVE_MEDIA__` switches the UI from the
    // webview Media Session API to the native Now Playing bridge (macOS only).
    // `__JESTY_OFFLINE_TOKEN__` authorizes the `/__offline/*` routes.
    let native = if native_media {
        "window.__JESTY_NATIVE_MEDIA__ = true;"
    } else {
        ""
    };
    let token = serde_json::to_string(offline_token).unwrap_or_else(|_| "\"\"".to_string());
    format!(
        "{native} window.__JESTY_DESKTOP__ = true; window.__JESTY_OFFLINE_TOKEN__ = {token}; try {{ if (!localStorage.getItem('jesty-server-url')) {{ localStorage.setItem('jesty-server-url', '{DEFAULT_SERVER_URL}'); }} }} catch (error) {{}}"
    )
}

fn main() {
    // Generate the secret before any loopback request handler can start.
    let _ = offline_token();
    // macOS reopens apps that were running at logout by default. Jesty lives in the
    // tray, so that brought it back every time the laptop was signed back in even
    // though the listener never opened it. Opt out so it only starts on demand.
    #[cfg(target_os = "macos")]
    disable_relaunch_on_login();

    tauri::Builder::default()
        // Registered first so a second launch only brings the running window back
        // instead of starting a new instance on a different UI origin.
        .plugin(tauri_plugin_single_instance::init(|app, _args, _cwd| {
            show_main_window(app);
        }))
        .plugin(tauri_plugin_updater::Builder::new().build())
        .plugin(shortcuts::plugin())
        .setup(|app| {
            // Registered before the UI server starts so a download request can
            // never arrive before the state exists.
            offline::init(app.handle())?;

            // Start the loopback bridge even in development so the Vite proxy
            // can reach the desktop routes (taskbar/media, offline files and the
            // mini player). The webview itself still loads from devUrl in dev.
            let bridge_port = start_ui_server(app.handle().clone())?;
            let url = if tauri::is_dev() {
                app.config()
                    .build
                    .dev_url
                    .clone()
                    .unwrap_or_else(|| "http://localhost:5173".parse().expect("valid dev URL"))
            } else {
                format!("http://127.0.0.1:{bridge_port}")
                    .parse()
                    .expect("valid UI URL")
            };
            mini::init(url.as_str());
            overlay::init(url.as_str());
            let allowed_origin = (
                url.scheme().to_string(),
                url.host_str().unwrap_or("").to_string(),
                url.port_or_known_default(),
            );

            // The macOS-only branch below mutates this; Windows and Linux use it
            // as-is, so silence the unused-mut warning there.
            #[allow(unused_mut)]
            let mut window = WebviewWindowBuilder::new(app, "main", WebviewUrl::External(url))
                .title("Jesty")
                .inner_size(1280.0, 820.0)
                // The layout switches to the phone tab bar below 900px, which
                // cannot hold the playlist list; the sidebar only collapses to
                // its icon rail from 1100px down, so keep the window above 900.
                .min_inner_size(940.0, 620.0)
                // Tauri's own drag-drop handler swallows HTML5 drags, which breaks
                // reordering the play queue and the file drop zone. The UI handles
                // drag and drop itself, so let the webview own it.
                .disable_drag_drop_handler()
                .initialization_script(default_server_script(
                    cfg!(target_os = "macos"),
                    offline_token(),
                ))
                // The initialization script carries the loopback bridge token;
                // never let the webview navigate to another origin that could
                // read it or call the local bridge routes.
                .on_navigation(move |target| {
                    if target.as_str() == "about:blank" {
                        return true;
                    }
                    if target.scheme() == "tauri" && target.host_str() == Some("localhost") {
                        return true;
                    }
                    target.scheme() == allowed_origin.0
                        && target.host_str().unwrap_or("") == allowed_origin.1
                        && target.port_or_known_default() == allowed_origin.2
                })
                // Links with target="_blank" (Deezer, releases, message links) open
                // in the system browser instead of being silently blocked. The
                // webview window is denied so a popup can never reuse this webview
                // configuration and its injected bridge token.
                .on_new_window(|url, _features| {
                    open_external_url(url.as_str());
                    tauri::webview::NewWindowResponse::Deny
                });

            // Let the traffic lights float over the app's own sidebar instead of
            // drawing a system-colored title bar above it.
            #[cfg(target_os = "macos")]
            {
                window = window
                    .title_bar_style(tauri::TitleBarStyle::Overlay)
                    .hidden_title(true);
            }

            let main_window = window.build()?;

            // Closing the window keeps Jesty (and playback) alive in the tray; the
            // explicit Quit item is the only way to stop the process.
            let hidden_window = main_window.clone();
            main_window.on_window_event(move |event| {
                if let WindowEvent::CloseRequested { api, .. } = event {
                    api.prevent_close();
                    let _ = hidden_window.hide();
                }
            });

            let show_item = MenuItem::with_id(app, "show", "Show Jesty", true, None::<&str>)?;
            let mini_item =
                MenuItem::with_id(app, "mini", "Show / hide mini player", true, None::<&str>)?;
            let overlay_item = MenuItem::with_id(
                app,
                "overlay",
                "Show / hide overlay HUD",
                true,
                None::<&str>,
            )?;
            let quit_item = MenuItem::with_id(app, "quit", "Quit Jesty", true, None::<&str>)?;
            let menu = Menu::with_items(app, &[&show_item, &mini_item, &overlay_item, &quit_item])?;
            let tray_builder = TrayIconBuilder::with_id("jesty-tray");
            #[cfg(target_os = "macos")]
            let tray_builder =
                tray_builder.icon_templated(tauri::include_image!("icons/tray-macos.png"));
            #[cfg(not(target_os = "macos"))]
            let tray_builder = tray_builder.icon(tauri::include_image!("icons/tray-color.png"));
            let _tray = tray_builder
                .tooltip("Jesty")
                .menu(&menu)
                .show_menu_on_left_click(false)
                .on_menu_event(|app, event| match event.id.as_ref() {
                    "show" => show_main_window(app),
                    "mini" => {
                        let _ = mini::toggle(app);
                    }
                    "overlay" => {
                        let _ = overlay::toggle(app);
                    }
                    "quit" => app.exit(0),
                    _ => {}
                })
                .on_tray_icon_event(|tray, event| {
                    if let TrayIconEvent::Click {
                        button: MouseButton::Left,
                        button_state: MouseButtonState::Up,
                        ..
                    } = event
                    {
                        show_main_window(tray.app_handle());
                    }
                })
                .build(app)?;

            media::init(app.handle());
            discord::init();
            power::init(app.handle());
            taskbar::init(app.handle());

            Ok(())
        })
        .build(tauri::generate_context!())
        .expect("error while building Jesty")
        .run(|app, event| {
            if let RunEvent::Exit = event {
                discord::shutdown();
                return;
            }
            // On macOS the app stays alive with no visible window, so clicking the
            // Dock icon should bring Jesty back instead of doing nothing. The
            // variant only exists there; Windows and Linux do not have it.
            #[cfg(target_os = "macos")]
            {
                if let RunEvent::Reopen { .. } = event {
                    show_main_window(app);
                }
            }
            #[cfg(not(target_os = "macos"))]
            {
                let _ = app;
            }
        });
}

/// Opts out of macOS's "reopen apps on login" behavior, which otherwise brings
/// the tray app back whenever the laptop is signed back in after a power-off.
#[cfg(target_os = "macos")]
fn disable_relaunch_on_login() {
    use objc::runtime::{Object, BOOL};
    use objc::{class, msg_send, sel, sel_impl};

    unsafe {
        let app: *mut Object = msg_send![class!(NSApplication), sharedApplication];
        if app.is_null() {
            return;
        }
        // The selector is deprecated on newer systems but still present; guard it
        // so a future removal cannot crash the shell. `BOOL` is `bool` on Apple
        // Silicon but `i8` on Intel, so the cast keeps both target builds happy.
        let responds: BOOL = msg_send![app, respondsToSelector: sel!(disableRelaunchOnLogin)];
        if responds as i8 != 0 {
            let _: () = msg_send![app, disableRelaunchOnLogin];
        }
    }
}

fn show_main_window(app: &tauri::AppHandle) {
    if let Some(window) = app.get_webview_window("main") {
        let _ = window.show();
        let _ = window.unminimize();
        let _ = window.set_focus();
    }
}

/// Answers the update endpoints the UI calls from the same loopback origin.
/// Updates are only installed when the user presses the button in the app, so a
/// running import or a listening session is never interrupted by a silent restart.
fn update_route(
    method: &Method,
    path: &str,
    app: &tauri::AppHandle,
) -> Option<Response<std::io::Cursor<Vec<u8>>>> {
    match (method, path) {
        // The shell is the only client that knows its own build number, so the UI
        // asks it for the version it shows in the listening panel.
        (Method::Get, "/__update/version") => Some(json_response(
            200,
            json!({ "version": app.package_info().version.to_string() }),
        )),
        (Method::Get, "/__update/check") => Some(json_response(200, check_updates(app))),
        (Method::Post, "/__update/install") => {
            let result = install_update(app);
            if result
                .get("installed")
                .and_then(|value| value.as_bool())
                .unwrap_or(false)
            {
                // Let the response reach the UI before the process restarts.
                let handle = app.clone();
                thread::spawn(move || {
                    thread::sleep(std::time::Duration::from_millis(600));
                    handle.restart();
                });
            }
            Some(json_response(200, result))
        }
        _ => None,
    }
}

/// Rejects a cross-site browser request to the loopback media route. Browsers
/// send `Origin` for cross-origin POSTs and modern WebKit adds
/// `Sec-Fetch-Site`; native clients send neither, so they still pass.
pub(crate) fn media_request_allowed(request: &tiny_http::Request) -> bool {
    let mut fetch_site: Option<&str> = None;
    let mut origin: Option<&str> = None;
    let mut host: Option<&str> = None;
    for header in request.headers() {
        let value = header.value.as_str();
        if header.field.equiv("Sec-Fetch-Site") {
            fetch_site = Some(value);
        } else if header.field.equiv("Origin") {
            origin = Some(value);
        } else if header.field.equiv("Host") {
            host = Some(value);
        }
    }

    // DNS rebinding lets an attacker's page keep its own origin while the name
    // resolves to loopback, so require the Host header to name loopback too.
    if let Some(value) = host {
        let name = host_header_name(value);
        if name != "127.0.0.1" && name != "localhost" && name != "[::1]" {
            return false;
        }
    }

    if let Some(site) = fetch_site {
        if !site.eq_ignore_ascii_case("same-origin") {
            return false;
        }
    }

    if let Some(value) = origin {
        let loopback = value.starts_with("http://127.0.0.1:")
            || value.starts_with("http://localhost:")
            || value == "tauri://localhost"
            || value == "http://tauri.localhost"
            || value == "https://tauri.localhost";
        if !loopback {
            return false;
        }
    }

    true
}

/// Rejects an unauthenticated `/__offline/*` request. The existing browser-origin
/// checks still apply, and the per-launch token must arrive either in the
/// `X-Jesty-Offline-Token` header or the `jesty_offline_token` query parameter.
pub(crate) fn offline_request_allowed(request: &tiny_http::Request, raw_url: &str) -> bool {
    if !media_request_allowed(request) {
        return false;
    }
    let header_token = request
        .headers()
        .iter()
        .find(|header| header.field.equiv(OFFLINE_TOKEN_HEADER))
        .map(|header| header.value.as_str());
    let query_token = offline::query_param(raw_url, OFFLINE_TOKEN_QUERY_PARAM);
    offline_token_matches(header_token, query_token.as_deref(), offline_token())
}

fn host_header_name(value: &str) -> &str {
    let trimmed = value.trim();
    if trimmed.starts_with('[') {
        return trimmed
            .find(']')
            .map(|end| &trimmed[..=end])
            .unwrap_or(trimmed);
    }
    match trimmed.rsplit_once(':') {
        Some((name, _)) if !name.contains(':') => name,
        _ => trimmed,
    }
}

pub(crate) fn offline_token_matches(
    header: Option<&str>,
    query: Option<&str>,
    expected: &str,
) -> bool {
    if expected.is_empty() {
        return false;
    }
    let header_ok = header.is_some_and(|value| constant_time_eq(value.trim(), expected));
    let query_ok = query.is_some_and(|value| constant_time_eq(value, expected));
    header_ok || query_ok
}

fn constant_time_eq(left: &str, right: &str) -> bool {
    let left = left.as_bytes();
    let right = right.as_bytes();
    if left.len() != right.len() {
        return false;
    }
    let mut difference = 0u8;
    for (a, b) in left.iter().zip(right) {
        difference |= a ^ b;
    }
    difference == 0
}

/// Syncs native macOS media command state (next/previous, like, shuffle) from
/// the webview over the same loopback origin.
static LAST_MEDIA_SEQUENCE: AtomicU64 = AtomicU64::new(0);

/// Accepts only frames newer than the last one handled. Requests are served on
/// separate threads, so without this an older state could overwrite a newer
/// track update in Discord and the macOS/taskbar bridges.
fn accepts_media_sequence(counter: &AtomicU64, sequence: u64) -> bool {
    let mut current = counter.load(Ordering::SeqCst);
    loop {
        if sequence <= current {
            return false;
        }
        match counter.compare_exchange(current, sequence, Ordering::SeqCst, Ordering::SeqCst) {
            Ok(_) => return true,
            Err(next) => current = next,
        }
    }
}

fn media_route(
    method: &Method,
    path: &str,
    raw_url: &str,
    request: &mut tiny_http::Request,
    app: &tauri::AppHandle,
) -> Option<Response<std::io::Cursor<Vec<u8>>>> {
    if path != "/__media/state" {
        return None;
    }
    if method != &Method::Post {
        return Some(json_response(405, json!({ "error": "use POST" })));
    }
    if !offline_request_allowed(request, raw_url) {
        return Some(json_response(403, json!({ "error": "forbidden" })));
    }

    let mut body = Vec::new();
    if request
        .as_reader()
        .take(4096)
        .read_to_end(&mut body)
        .is_err()
    {
        return Some(json_response(
            400,
            json!({ "error": "could not read body" }),
        ));
    }
    let payload: serde_json::Value = match serde_json::from_slice(&body) {
        Ok(payload) => payload,
        Err(_) => return Some(json_response(400, json!({ "error": "invalid JSON" }))),
    };

    if let Some(sequence) = payload.get("seq").and_then(|value| value.as_u64()) {
        if !accepts_media_sequence(&LAST_MEDIA_SEQUENCE, sequence) {
            return Some(json_response(200, json!({ "ok": true, "stale": true })));
        }
    }

    media::sync_state(app, &payload);
    discord::sync_state(&payload);
    taskbar::sync_state(app, &payload);
    Some(json_response(200, json!({ "ok": true })))
}

fn audio_route(
    method: &Method,
    path: &str,
    raw_url: &str,
    request: &tiny_http::Request,
) -> Option<Response<std::io::Cursor<Vec<u8>>>> {
    if path != "/__audio/output" {
        return None;
    }
    if method != &Method::Get {
        return Some(json_response(405, json!({ "error": "use GET" })));
    }
    if !offline_request_allowed(request, raw_url) {
        return Some(json_response(403, json!({ "error": "forbidden" })));
    }
    Some(match audio::default_output_device() {
        Some(device) => json_response(200, json!({ "name": device.name, "id": device.id })),
        None => json_response(200, json!({ "name": null, "id": null })),
    })
}

fn mini_route(
    method: &Method,
    path: &str,
    raw_url: &str,
    app: &tauri::AppHandle,
) -> Option<Response<std::io::Cursor<Vec<u8>>>> {
    if !path.starts_with("/__mini/") {
        return None;
    }
    if method != &Method::Post {
        return Some(json_response(405, json!({ "error": "use POST" })));
    }

    match path {
        "/__mini/toggle" => Some(match mini::toggle(app) {
            Ok(visible) => json_response(200, json!({ "visible": visible })),
            Err(error) => json_response(500, json!({ "error": error })),
        }),
        "/__mini/resize" => {
            let width = offline::query_param(raw_url, "width")
                .and_then(|value| value.parse::<f64>().ok())
                .unwrap_or(380.0);
            let height = offline::query_param(raw_url, "height")
                .and_then(|value| value.parse::<f64>().ok())
                .unwrap_or(116.0);
            let placement = mini::resize(app, width, height);
            Some(json_response(
                200,
                json!({ "ok": true, "placement": placement }),
            ))
        }
        "/__mini/show-main" => {
            show_main_window(app);
            Some(json_response(200, json!({ "ok": true })))
        }
        _ => Some(json_response(404, json!({ "error": "not found" }))),
    }
}

fn overlay_route(
    method: &Method,
    path: &str,
    raw_url: &str,
    app: &tauri::AppHandle,
) -> Option<Response<std::io::Cursor<Vec<u8>>>> {
    if !path.starts_with("/__overlay/") {
        return None;
    }
    if path == "/__overlay/status" && method == &Method::Get {
        return Some(json_response(
            200,
            json!({
                "interactive": overlay::interactive(),
                "visible": overlay::visible(app),
            }),
        ));
    }
    if method != &Method::Post {
        return Some(json_response(405, json!({ "error": "use POST" })));
    }

    match path {
        "/__overlay/toggle" => Some(match overlay::toggle(app) {
            Ok(visible) => json_response(200, json!({ "visible": visible })),
            Err(error) => json_response(500, json!({ "error": error })),
        }),
        "/__overlay/mode" => {
            let interactive = offline::query_param(raw_url, "interactive")
                .map(|value| value == "1" || value.eq_ignore_ascii_case("true"))
                .unwrap_or(false);
            Some(match overlay::set_interactive(app, interactive) {
                Ok(active) => json_response(200, json!({ "interactive": active })),
                Err(error) => json_response(500, json!({ "error": error })),
            })
        }
        "/__overlay/visible" => {
            let visible = offline::query_param(raw_url, "visible")
                .map(|value| value == "1" || value.eq_ignore_ascii_case("true"))
                .unwrap_or(false);
            Some(match overlay::set_visible(app, visible) {
                Ok(shown) => json_response(200, json!({ "visible": shown })),
                Err(error) => json_response(500, json!({ "error": error })),
            })
        }
        _ => Some(json_response(404, json!({ "error": "not found" }))),
    }
}

/// Keeps the native global shortcuts in sync with the keybinds stored by the UI
/// and suspends them while the settings card is recording a new key.
fn keybinds_route(
    method: &Method,
    path: &str,
    raw_url: &str,
    request: &mut tiny_http::Request,
    app: &tauri::AppHandle,
) -> Option<Response<std::io::Cursor<Vec<u8>>>> {
    if !path.starts_with("/__keybinds/") {
        return None;
    }
    if method != &Method::Post {
        return Some(json_response(405, json!({ "error": "use POST" })));
    }
    if !offline_request_allowed(request, raw_url) {
        return Some(json_response(403, json!({ "error": "forbidden" })));
    }

    let mut body = Vec::new();
    if request
        .as_reader()
        .take(8192)
        .read_to_end(&mut body)
        .is_err()
    {
        return Some(json_response(
            400,
            json!({ "error": "could not read body" }),
        ));
    }
    let payload: serde_json::Value = match serde_json::from_slice(&body) {
        Ok(payload) => payload,
        Err(_) => return Some(json_response(400, json!({ "error": "invalid JSON" }))),
    };

    match path {
        "/__keybinds/sync" => match shortcuts::sync(app, &payload) {
            Ok(result) => Some(json_response(200, result)),
            Err(error) => Some(json_response(400, json!({ "error": error }))),
        },
        "/__keybinds/suspend" => {
            let suspended = payload
                .get("suspended")
                .and_then(serde_json::Value::as_bool)
                .unwrap_or(false);
            shortcuts::set_suspended(app, suspended);
            Some(json_response(
                200,
                json!({ "ok": true, "suspended": suspended }),
            ))
        }
        _ => Some(json_response(404, json!({ "error": "not found" }))),
    }
}

fn check_updates(app: &tauri::AppHandle) -> serde_json::Value {
    if tauri::is_dev() {
        return json!({
            "supported": false,
            "available": false,
            "error": "Updates are disabled in development builds."
        });
    }

    let updater = match app.updater() {
        Ok(updater) => updater,
        Err(error) => {
            return json!({
                "supported": false,
                "available": false,
                "error": error.to_string()
            })
        }
    };

    match tauri::async_runtime::block_on(updater.check()) {
        Ok(Some(update)) => json!({
            "supported": true,
            "available": true,
            "version": update.version
        }),
        Ok(None) => json!({ "supported": true, "available": false }),
        Err(error) => json!({
            "supported": true,
            "available": false,
            "error": error.to_string()
        }),
    }
}

static UPDATE_INSTALLING: AtomicBool = AtomicBool::new(false);

pub(crate) fn open_external_url(url: &str) {
    let lower = url.to_ascii_lowercase();
    if !(lower.starts_with("http://") || lower.starts_with("https://"))
        || url.contains('"')
        || url
            .chars()
            .any(|character| character.is_control() || character.is_whitespace())
    {
        return;
    }

    #[cfg(target_os = "macos")]
    let _ = std::process::Command::new("open").arg(url).spawn();
    #[cfg(target_os = "windows")]
    {
        // ShellExecuteW takes the URL as a plain string, so cmd metacharacters
        // such as %VAR% in a link can never be expanded by a shell.
        use windows::core::PCWSTR;
        use windows::Win32::UI::Shell::ShellExecuteW;
        use windows::Win32::UI::WindowsAndMessaging::SW_SHOWNORMAL;

        let operation: Vec<u16> = "open\0".encode_utf16().collect();
        let file: Vec<u16> = url.encode_utf16().chain(std::iter::once(0)).collect();
        unsafe {
            ShellExecuteW(
                None,
                PCWSTR(operation.as_ptr()),
                PCWSTR(file.as_ptr()),
                PCWSTR::null(),
                PCWSTR::null(),
                SW_SHOWNORMAL,
            );
        }
    }
    #[cfg(all(not(target_os = "macos"), not(target_os = "windows")))]
    let _ = std::process::Command::new("xdg-open").arg(url).spawn();
}

fn install_update(app: &tauri::AppHandle) -> serde_json::Value {
    // Two quick clicks must not start two downloads/installs at once.
    if UPDATE_INSTALLING
        .compare_exchange(false, true, Ordering::SeqCst, Ordering::SeqCst)
        .is_err()
    {
        return json!({
            "installed": false,
            "error": "An update is already being installed."
        });
    }

    let result = install_update_once(app);
    if !result
        .get("installed")
        .and_then(|value| value.as_bool())
        .unwrap_or(false)
    {
        UPDATE_INSTALLING.store(false, Ordering::SeqCst);
    }
    result
}

fn install_update_once(app: &tauri::AppHandle) -> serde_json::Value {
    if tauri::is_dev() {
        return json!({
            "installed": false,
            "error": "Updates are disabled in development builds."
        });
    }

    let updater = match app.updater() {
        Ok(updater) => updater,
        Err(error) => return json!({ "installed": false, "error": error.to_string() }),
    };

    let update = match tauri::async_runtime::block_on(updater.check()) {
        Ok(Some(update)) => update,
        Ok(None) => return json!({ "installed": false, "error": "Jesty is already up to date." }),
        Err(error) => return json!({ "installed": false, "error": error.to_string() }),
    };

    let version = update.version.clone();
    match tauri::async_runtime::block_on(update.download_and_install(|_, _| {}, || {})) {
        Ok(()) => json!({ "installed": true, "version": version }),
        Err(error) => json!({ "installed": false, "error": error.to_string() }),
    }
}

pub(crate) fn json_response(
    status: u16,
    body: serde_json::Value,
) -> Response<std::io::Cursor<Vec<u8>>> {
    let content_type = Header::from_bytes(
        &b"Content-Type"[..],
        &b"application/json; charset=utf-8"[..],
    )
    .expect("valid content type header");
    let cache_control =
        Header::from_bytes(&b"Cache-Control"[..], &b"no-store"[..]).expect("valid cache header");

    Response::from_data(body.to_string().into_bytes())
        .with_status_code(StatusCode(status))
        .with_header(content_type)
        .with_header(cache_control)
}

/// Starts a tiny static file server for the embedded UI and returns its port.
/// The preferred port is fixed so the webview origin (and its storage: session,
/// theme, chosen server) survives restarts. If it is still held for a moment by
/// the previous process during an update, wait briefly before moving to the next
/// deterministic port; a random port would change the origin and lose the session
/// on every launch while the preferred one is busy.
fn start_ui_server(app: tauri::AppHandle) -> io::Result<u16> {
    let server = bind_ui_server()?;

    let port = server
        .server_addr()
        .to_ip()
        .ok_or_else(|| io::Error::other("the UI server did not bind to a TCP address"))?
        .port();

    thread::spawn(move || {
        for request in server.incoming_requests() {
            // One request per thread: a large upload or a streaming track must not
            // stall the UI assets and the media-state calls behind it.
            let app = app.clone();
            thread::spawn(move || serve_request(request, &app));
        }
    });

    Ok(port)
}

fn bind_ui_server() -> io::Result<Server> {
    let mut last_error = String::new();
    for attempt in 0..20 {
        match Server::http(("127.0.0.1", UI_PORT)) {
            Ok(server) => return Ok(server),
            Err(error) => {
                last_error = error.to_string();
                if attempt < 19 {
                    thread::sleep(std::time::Duration::from_millis(150));
                }
            }
        }
    }
    for offset in 1..=9u16 {
        if let Ok(server) = Server::http(("127.0.0.1", UI_PORT + offset)) {
            return Ok(server);
        }
    }
    Server::http(("127.0.0.1", 0)).map_err(|error| {
        io::Error::other(format!(
            "could not bind the UI server ({last_error}; fallback {error})"
        ))
    })
}

fn serve_request(mut request: tiny_http::Request, app: &tauri::AppHandle) {
    let raw_url = request.url().to_string();
    let path = raw_url
        .split(|c| c == '?' || c == '#')
        .next()
        .unwrap_or("/");
    let method = request.method().clone();

    // The update, media and mini-window bridge endpoints use the same per-launch
    // token as offline files, so another local process or tab cannot drive the app.
    if (path.starts_with("/__update/")
        || path.starts_with("/__media/")
        || path.starts_with("/__mini/")
        || path.starts_with("/__overlay/")
        || path.starts_with("/__audio/")
        || path.starts_with("/__keybinds/"))
        && !offline_request_allowed(&request, &raw_url)
    {
        let _ = request.respond(json_response(403, json!({ "error": "forbidden" })));
        return;
    }

    if let Some(response) = update_route(&method, path, app) {
        let _ = request.respond(response);
        return;
    }

    if let Some(response) = media_route(&method, path, &raw_url, &mut request, app) {
        let _ = request.respond(response);
        return;
    }

    if let Some(response) = audio_route(&method, path, &raw_url, &request) {
        let _ = request.respond(response);
        return;
    }

    if let Some(response) = mini_route(&method, path, &raw_url, app) {
        let _ = request.respond(response);
        return;
    }

    if let Some(response) = overlay_route(&method, path, &raw_url, app) {
        let _ = request.respond(response);
        return;
    }

    if let Some(response) = keybinds_route(&method, path, &raw_url, &mut request, app) {
        let _ = request.respond(response);
        return;
    }

    if let Some(response) = offline::route(&method, path, &raw_url, &mut request, app) {
        let _ = request.respond(response);
        return;
    }

    if method != Method::Get && method != Method::Head {
        let _ = request.respond(Response::empty(StatusCode(405)));
        return;
    }

    let relative = path.trim_start_matches('/');

    let (body, mime) = if relative.is_empty() {
        index_asset()
    } else if let Some(file) = UI.get_file(relative) {
        (file.contents().to_vec(), mime_for(relative))
    } else if !relative.contains('.') {
        // Client-side routes fall back to the SPA entry point.
        index_asset()
    } else {
        let _ = request.respond(Response::empty(StatusCode(404)));
        return;
    };

    let content_type = Header::from_bytes(&b"Content-Type"[..], mime.as_bytes())
        .expect("valid content type header");
    let cache_control =
        Header::from_bytes(&b"Cache-Control"[..], &b"no-cache"[..]).expect("valid cache header");
    let csp = Header::from_bytes(
        &b"Content-Security-Policy"[..],
        CONTENT_SECURITY_POLICY.as_bytes(),
    )
    .expect("valid CSP header");

    let _ = request.respond(
        Response::from_data(body)
            // Keep Content-Length instead of chunking anything over 32 KiB; the
            // webview caches assets better and the audio path needs a real length.
            .with_chunked_threshold(usize::MAX)
            .with_header(content_type)
            .with_header(cache_control)
            .with_header(csp),
    );
}

fn index_asset() -> (Vec<u8>, &'static str) {
    match UI.get_file("index.html") {
        Some(file) => (file.contents().to_vec(), "text/html; charset=utf-8"),
        None => (
            b"Jesty UI is missing. Run `npm run build:ui` and rebuild the app.".to_vec(),
            "text/plain; charset=utf-8",
        ),
    }
}

pub(crate) fn mime_for(path: &str) -> &'static str {
    match path
        .rsplit('.')
        .next()
        .unwrap_or("")
        .to_ascii_lowercase()
        .as_str()
    {
        "html" => "text/html; charset=utf-8",
        "js" | "mjs" => "text/javascript; charset=utf-8",
        "css" => "text/css; charset=utf-8",
        "json" | "map" => "application/json",
        "mp3" => "audio/mpeg",
        "m4a" | "aac" => "audio/mp4",
        "flac" => "audio/flac",
        "ogg" | "opus" => "audio/ogg",
        "wav" => "audio/wav",
        "svg" => "image/svg+xml",
        "png" => "image/png",
        "jpg" | "jpeg" => "image/jpeg",
        "webp" => "image/webp",
        "gif" => "image/gif",
        "ico" => "image/x-icon",
        "woff" => "font/woff",
        "woff2" => "font/woff2",
        "ttf" => "font/ttf",
        "txt" => "text/plain; charset=utf-8",
        _ => "application/octet-stream",
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn offline_token_is_required() {
        let expected = "a".repeat(64);
        assert!(offline_token_matches(Some(&expected), None, &expected));
        assert!(offline_token_matches(None, Some(&expected), &expected));
        assert!(!offline_token_matches(None, None, &expected));
        assert!(!offline_token_matches(Some("wrong"), None, &expected));
        assert!(!offline_token_matches(
            None,
            Some(&expected[..32]),
            &expected
        ));
        assert!(!offline_token_matches(Some(""), Some(""), ""));
    }

    #[test]
    fn offline_token_has_high_entropy() {
        let token = offline_token();
        assert_eq!(token.len(), 64);
        assert!(token.chars().all(|character| character.is_ascii_hexdigit()));
    }

    #[test]
    fn parses_ipv6_host_headers() {
        assert_eq!(host_header_name("[::1]"), "[::1]");
        assert_eq!(host_header_name("[::1]:43117"), "[::1]");
        assert_eq!(host_header_name("127.0.0.1:43117"), "127.0.0.1");
        assert_eq!(host_header_name("localhost"), "localhost");
        assert_eq!(host_header_name("example.com:80"), "example.com");
    }

    #[test]
    fn initialization_script_exposes_the_offline_token() {
        let script = default_server_script(false, "deadbeef");
        assert!(script.contains("window.__JESTY_DESKTOP__ = true;"));
        assert!(script.contains("window.__JESTY_OFFLINE_TOKEN__ = \"deadbeef\";"));
    }

    #[test]
    fn media_sequence_drops_stale_and_duplicate_frames() {
        let counter = AtomicU64::new(0);
        assert!(accepts_media_sequence(&counter, 2));
        assert!(!accepts_media_sequence(&counter, 1));
        assert!(!accepts_media_sequence(&counter, 2));
        assert!(accepts_media_sequence(&counter, 3));
    }
}
