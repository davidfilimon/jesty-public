//! Global keyboard shortcuts synced from the UI keybind settings.
//!
//! The UI stores the shortcuts in localStorage and POSTs them to `/__keybinds/*`.
//! This module turns the W3C `KeyboardEvent.code` names into native global
//! shortcuts, so playback and the overlay respond even when Jesty is in the
//! background or only its tray icon is visible.

use serde_json::{json, Map, Value};
use std::collections::HashSet;
use std::sync::atomic::{AtomicBool, AtomicU64, Ordering};
use std::sync::{Mutex, OnceLock};
use std::thread;
use std::time::Duration;
use tauri::plugin::TauriPlugin;
use tauri::{AppHandle, Manager};
use tauri_plugin_global_shortcut::{Code, GlobalShortcutExt, Modifiers, Shortcut};
#[cfg(not(target_os = "windows"))]
use tauri_plugin_global_shortcut::{ShortcutEvent, ShortcutState};

const VOLUME_REPEAT_INTERVAL: Duration = Duration::from_millis(120);
const VOLUME_REPEAT_STEPS: usize = 50;

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
enum Action {
    PlayPause,
    Previous,
    Next,
    ToggleOverlay,
    VolumeUp,
    VolumeDown,
}

impl Action {
    const ALL: [Action; 6] = [
        Action::PlayPause,
        Action::Previous,
        Action::Next,
        Action::ToggleOverlay,
        Action::VolumeUp,
        Action::VolumeDown,
    ];

    fn id(self) -> &'static str {
        match self {
            Action::PlayPause => "playPause",
            Action::Previous => "previous",
            Action::Next => "next",
            Action::ToggleOverlay => "toggleOverlay",
            Action::VolumeUp => "volumeUp",
            Action::VolumeDown => "volumeDown",
        }
    }

    #[allow(dead_code)]
    fn from_id(id: &str) -> Option<Self> {
        match id {
            "playPause" => Some(Action::PlayPause),
            "previous" => Some(Action::Previous),
            "next" => Some(Action::Next),
            "toggleOverlay" => Some(Action::ToggleOverlay),
            "volumeUp" => Some(Action::VolumeUp),
            "volumeDown" => Some(Action::VolumeDown),
            _ => None,
        }
    }

    #[allow(dead_code)]
    fn label(self) -> &'static str {
        match self {
            Action::PlayPause => "Play / pause",
            Action::Previous => "Previous track",
            Action::Next => "Next track",
            Action::ToggleOverlay => "Show / hide overlay",
            Action::VolumeUp => "Volume up",
            Action::VolumeDown => "Volume down",
        }
    }

    fn media_event(self) -> Option<&'static str> {
        match self {
            Action::PlayPause => Some("toggle"),
            Action::Previous => Some("previous"),
            Action::Next => Some("next"),
            Action::VolumeUp => Some("volumeUp"),
            Action::VolumeDown => Some("volumeDown"),
            Action::ToggleOverlay => None,
        }
    }
}

/// Synchronizes unregister/re-register calls coming from the settings UI.
static SYNC_LOCK: Mutex<()> = Mutex::new(());
static SUSPENDED: AtomicBool = AtomicBool::new(false);
static LAST_BINDINGS: Mutex<Vec<(Action, Shortcut)>> = Mutex::new(Vec::new());
static VOLUME_UP_GENERATION: AtomicU64 = AtomicU64::new(0);
static VOLUME_DOWN_GENERATION: AtomicU64 = AtomicU64::new(0);

/// The UI keybind recorder never allows these keys; reject them here too so an
/// edited localStorage value cannot take over Escape or a bare modifier.
const RESERVED_CODES: &[&str] = &[
    "ShiftLeft",
    "ShiftRight",
    "ControlLeft",
    "ControlRight",
    "AltLeft",
    "AltRight",
    "MetaLeft",
    "MetaRight",
    "CapsLock",
    "Fn",
    "FnLock",
    "ContextMenu",
    "Escape",
    "Backspace",
    "Delete",
    "Tab",
    "Space",
];

pub fn plugin() -> TauriPlugin<tauri::Wry> {
    tauri_plugin_global_shortcut::Builder::new().build()
}

/// Installs platform-specific global shortcut support. On Windows a low-level
/// keyboard hook also receives keys while a game has focus (RegisterHotKey can
/// be swallowed by raw-input games).
pub fn init(app: &AppHandle) {
    #[cfg(target_os = "windows")]
    windows_hook::install(app);
    #[cfg(not(target_os = "windows"))]
    let _ = app;
}

/// Replaces the active global shortcuts with the bindings from the UI payload.
pub fn sync(app: &AppHandle, payload: &Value) -> Result<Value, String> {
    let bindings = payload
        .get("bindings")
        .and_then(Value::as_object)
        .ok_or_else(|| "expected a bindings object".to_string())?;
    let resume = payload
        .get("resume")
        .and_then(Value::as_bool)
        .unwrap_or(false);

    let _guard = SYNC_LOCK.lock().unwrap_or_else(|error| error.into_inner());
    if resume {
        SUSPENDED.store(false, Ordering::SeqCst);
    }
    stop_volume_repeat(Action::VolumeUp);
    stop_volume_repeat(Action::VolumeDown);

    let (resolved, mut parse_errors) = resolve_bindings(bindings);
    *LAST_BINDINGS
        .lock()
        .unwrap_or_else(|error| error.into_inner()) = resolved.clone();

    let mut errors: Vec<Value> = Vec::new();
    errors.append(&mut parse_errors);

    let (backend, registered, mut register_errors) = if SUSPENDED.load(Ordering::SeqCst) {
        let _ = app.global_shortcut().unregister_all();
        (default_backend_name(), Vec::new(), Vec::new())
    } else {
        register_platform_locked(app, &resolved)
    };
    errors.append(&mut register_errors);

    Ok(json!({
        "backend": backend,
        "registered": registered,
        "errors": errors,
    }))
}

fn default_backend_name() -> &'static str {
    #[cfg(target_os = "linux")]
    {
        if wayland_portal::is_wayland_session() {
            return "wayland-portal";
        }
        return "x11";
    }
    #[cfg(not(target_os = "linux"))]
    {
        "native"
    }
}

fn register_platform_locked(
    app: &AppHandle,
    resolved: &[(Action, Shortcut)],
) -> (&'static str, Vec<&'static str>, Vec<Value>) {
    #[cfg(target_os = "linux")]
    {
        if wayland_portal::is_wayland_session() {
            match wayland_portal::sync(app, resolved) {
                Ok(registered) => {
                    let _ = app.global_shortcut().unregister_all();
                    return ("wayland-portal", registered, Vec::new());
                }
                Err(portal_error) => {
                    // Fall back to X11/XWayland when the compositor does not
                    // expose org.freedesktop.portal.GlobalShortcuts. If DISPLAY
                    // is absent as well, report the portal error directly so the
                    // UI does not silently assume global shortcuts are active.
                    if std::env::var_os("DISPLAY").is_none() {
                        let errors = resolved
                            .iter()
                            .map(|&(action, _)| {
                                json!({
                                    "action": action.id(),
                                    "error": format!(
                                        "Wayland global shortcuts portal unavailable ({portal_error})"
                                    ),
                                })
                            })
                            .collect();
                        return ("wayland-portal", Vec::new(), errors);
                    }
                    let (registered, mut errors) = register_plugin_locked(app, resolved);
                    if errors.is_empty() && !resolved.is_empty() {
                        errors.push(json!({
                            "error": format!(
                                "Wayland portal unavailable ({portal_error}); using XWayland fallback, which only receives keys from X11 apps."
                            ),
                        }));
                    }
                    return ("x11", registered, errors);
                }
            }
        }
    }

    let (registered, errors) = register_plugin_locked(app, resolved);
    (default_backend_name(), registered, errors)
}

fn register_plugin_locked(
    app: &AppHandle,
    resolved: &[(Action, Shortcut)],
) -> (Vec<&'static str>, Vec<Value>) {
    // Windows binds the shortcuts through the low-level keyboard hook in
    // `windows_hook` so they also fire while a game with raw input has focus.
    #[cfg(target_os = "windows")]
    {
        let _ = app;
        let registered = resolved.iter().map(|(action, _)| action.id()).collect();
        return (registered, Vec::new());
    }
    #[cfg(not(target_os = "windows"))]
    {
        let manager = app.global_shortcut();
        let mut registered = Vec::new();
        let mut errors = Vec::new();
        if let Err(error) = manager.unregister_all() {
            errors.push(json!({ "error": error.to_string() }));
        }
        for &(action, shortcut) in resolved {
            let result = manager.on_shortcut(shortcut, move |app, _shortcut, event| {
                handle_shortcut(app, action, event);
            });
            match result {
                Ok(()) => registered.push(action.id()),
                Err(error) => errors.push(json!({
                    "action": action.id(),
                    "error": error.to_string(),
                })),
            }
        }
        (registered, errors)
    }
}

pub fn set_suspended(app: &AppHandle, suspended: bool) {
    let _guard = SYNC_LOCK.lock().unwrap_or_else(|error| error.into_inner());
    SUSPENDED.store(suspended, Ordering::SeqCst);
    stop_volume_repeat(Action::VolumeUp);
    stop_volume_repeat(Action::VolumeDown);

    if suspended {
        // Actually unregister while recording: an OS-level hotkey can consume
        // the key before the settings card receives the keydown event.
        let _ = app.global_shortcut().unregister_all();
        return;
    }

    let resolved = LAST_BINDINGS
        .lock()
        .unwrap_or_else(|error| error.into_inner())
        .clone();
    let _ = register_platform_locked(app, &resolved);
}

fn resolve_bindings(bindings: &Map<String, Value>) -> (Vec<(Action, Shortcut)>, Vec<Value>) {
    let mut resolved = Vec::new();
    let mut errors = Vec::new();
    let mut seen = HashSet::new();

    for action in Action::ALL {
        let Some(value) = bindings.get(action.id()) else {
            continue;
        };
        if value.is_null() {
            continue;
        }
        let Some(raw) = value.as_str() else {
            errors.push(json!({
                "action": action.id(),
                "error": "expected a KeyboardEvent.code or chord string or null",
            }));
            continue;
        };
        let Some((modifiers, code)) = parse_shortcut(raw) else {
            errors.push(json!({
                "action": action.id(),
                "key": raw,
                "error": "unsupported shortcut key",
            }));
            continue;
        };
        let shortcut = Shortcut::new(modifiers, code);
        if !seen.insert(shortcut) {
            errors.push(json!({
                "action": action.id(),
                "key": raw,
                "error": "duplicate shortcut key",
            }));
            continue;
        }
        resolved.push((action, shortcut));
    }

    (resolved, errors)
}

/// Parses either a bare W3C `KeyboardEvent.code` or a modifier chord such as
/// `Ctrl+Shift+KeyP`; the UI always sends modifiers first in a canonical order.
fn parse_shortcut(value: &str) -> Option<(Option<Modifiers>, Code)> {
    if value.is_empty() || value.len() > 128 {
        return None;
    }

    let parts: Vec<&str> = value.split('+').collect();
    let (key_part, modifier_parts) = parts.split_last()?;
    let code = parse_code(key_part)?;
    let mut modifiers = Modifiers::empty();
    for part in modifier_parts {
        let modifier = match *part {
            "Ctrl" | "Control" => Modifiers::CONTROL,
            "Alt" => Modifiers::ALT,
            "Shift" => Modifiers::SHIFT,
            "Meta" | "Super" | "Cmd" => Modifiers::META,
            _ => return None,
        };
        if modifiers.contains(modifier) {
            return None;
        }
        modifiers.insert(modifier);
    }

    Some(((!modifiers.is_empty()).then_some(modifiers), code))
}

fn parse_code(value: &str) -> Option<Code> {
    if value.is_empty()
        || value.len() > 32
        || !value.bytes().all(|byte| byte.is_ascii_alphanumeric())
        || RESERVED_CODES.contains(&value)
    {
        return None;
    }
    let code = value.parse::<Code>().ok()?;
    if code == Code::Unidentified {
        return None;
    }
    Some(code)
}

#[cfg(not(target_os = "windows"))]
fn handle_shortcut(app: &AppHandle, action: Action, event: ShortcutEvent) {
    if SUSPENDED.load(Ordering::SeqCst) {
        return;
    }

    match action {
        Action::VolumeUp | Action::VolumeDown => {
            if event.state == ShortcutState::Pressed {
                start_volume_repeat(app, action);
            } else if event.state == ShortcutState::Released {
                stop_volume_repeat(action);
            }
        }
        _ if event.state == ShortcutState::Pressed => perform(app, action),
        _ => {}
    }
}

fn perform(app: &AppHandle, action: Action) {
    if let Some(event) = action.media_event() {
        dispatch_media_event(app, event);
        return;
    }
    if action == Action::ToggleOverlay {
        let handle = app.clone();
        let _ = app.run_on_main_thread(move || {
            let _ = crate::overlay::toggle_interactive(&handle);
        });
    }
}

fn dispatch_media_event(app: &AppHandle, event: &'static str) {
    let handle = app.clone();
    let _ = app.run_on_main_thread(move || {
        if let Some(window) = handle.get_webview_window("main") {
            let _ = window.eval(&format!(
                "window.__jestyMediaEvent&&window.__jestyMediaEvent('{event}')"
            ));
        }
    });
}

/// Formats a shortcut using the XDG Shortcuts Specification v1 syntax expected
/// by `org.freedesktop.portal.GlobalShortcuts` (`preferred_trigger`).
#[allow(dead_code)]
fn format_xdg_trigger(shortcut: Shortcut) -> Option<String> {
    let key = xdg_keysym_name(shortcut.key)?;
    let mut parts: Vec<&str> = Vec::new();
    if shortcut.mods.contains(Modifiers::CONTROL) {
        parts.push("CTRL");
    }
    if shortcut.mods.contains(Modifiers::ALT) {
        parts.push("ALT");
    }
    if shortcut.mods.contains(Modifiers::SHIFT) {
        parts.push("SHIFT");
    }
    if shortcut.mods.intersects(Modifiers::META | Modifiers::SUPER) {
        parts.push("LOGO");
    }
    parts.push(key);
    Some(parts.join("+"))
}

#[allow(dead_code)]
fn xdg_keysym_name(code: Code) -> Option<&'static str> {
    Some(match code {
        Code::KeyA => "a",
        Code::KeyB => "b",
        Code::KeyC => "c",
        Code::KeyD => "d",
        Code::KeyE => "e",
        Code::KeyF => "f",
        Code::KeyG => "g",
        Code::KeyH => "h",
        Code::KeyI => "i",
        Code::KeyJ => "j",
        Code::KeyK => "k",
        Code::KeyL => "l",
        Code::KeyM => "m",
        Code::KeyN => "n",
        Code::KeyO => "o",
        Code::KeyP => "p",
        Code::KeyQ => "q",
        Code::KeyR => "r",
        Code::KeyS => "s",
        Code::KeyT => "t",
        Code::KeyU => "u",
        Code::KeyV => "v",
        Code::KeyW => "w",
        Code::KeyX => "x",
        Code::KeyY => "y",
        Code::KeyZ => "z",
        Code::Digit0 => "0",
        Code::Digit1 => "1",
        Code::Digit2 => "2",
        Code::Digit3 => "3",
        Code::Digit4 => "4",
        Code::Digit5 => "5",
        Code::Digit6 => "6",
        Code::Digit7 => "7",
        Code::Digit8 => "8",
        Code::Digit9 => "9",
        Code::F1 => "F1",
        Code::F2 => "F2",
        Code::F3 => "F3",
        Code::F4 => "F4",
        Code::F5 => "F5",
        Code::F6 => "F6",
        Code::F7 => "F7",
        Code::F8 => "F8",
        Code::F9 => "F9",
        Code::F10 => "F10",
        Code::F11 => "F11",
        Code::F12 => "F12",
        Code::F13 => "F13",
        Code::F14 => "F14",
        Code::F15 => "F15",
        Code::F16 => "F16",
        Code::F17 => "F17",
        Code::F18 => "F18",
        Code::F19 => "F19",
        Code::F20 => "F20",
        Code::F21 => "F21",
        Code::F22 => "F22",
        Code::F23 => "F23",
        Code::F24 => "F24",
        Code::ArrowUp => "Up",
        Code::ArrowDown => "Down",
        Code::ArrowLeft => "Left",
        Code::ArrowRight => "Right",
        Code::Home => "Home",
        Code::End => "End",
        Code::PageUp => "Page_Up",
        Code::PageDown => "Page_Down",
        Code::Insert => "Insert",
        Code::Enter => "Return",
        Code::Comma => "comma",
        Code::Period => "period",
        Code::Slash => "slash",
        Code::Semicolon => "semicolon",
        Code::Quote => "apostrophe",
        Code::BracketLeft => "bracketleft",
        Code::BracketRight => "bracketright",
        Code::Backslash => "backslash",
        Code::Minus => "minus",
        Code::Equal => "equal",
        Code::Backquote => "grave",
        Code::Numpad0 => "KP_0",
        Code::Numpad1 => "KP_1",
        Code::Numpad2 => "KP_2",
        Code::Numpad3 => "KP_3",
        Code::Numpad4 => "KP_4",
        Code::Numpad5 => "KP_5",
        Code::Numpad6 => "KP_6",
        Code::Numpad7 => "KP_7",
        Code::Numpad8 => "KP_8",
        Code::Numpad9 => "KP_9",
        Code::NumpadAdd => "KP_Add",
        Code::NumpadSubtract => "KP_Subtract",
        Code::NumpadMultiply => "KP_Multiply",
        Code::NumpadDivide => "KP_Divide",
        Code::NumpadDecimal => "KP_Decimal",
        Code::NumpadEnter => "KP_Enter",
        Code::MediaPlay => "XF86AudioPlay",
        Code::MediaPause => "XF86AudioPause",
        Code::MediaPlayPause => "XF86AudioPlay",
        Code::MediaStop => "XF86AudioStop",
        Code::MediaTrackNext => "XF86AudioNext",
        Code::MediaTrackPrevious => "XF86AudioPrev",
        Code::AudioVolumeUp => "XF86AudioRaiseVolume",
        Code::AudioVolumeDown => "XF86AudioLowerVolume",
        Code::AudioVolumeMute => "XF86AudioMute",
        _ => return None,
    })
}

#[cfg(target_os = "linux")]
mod wayland_portal {
    use super::{format_xdg_trigger, handle_shortcut, Action};
    use gio::glib::{self, variant::ObjectPath, Variant, VariantDict, VariantTy};
    use std::sync::atomic::{AtomicU64, Ordering};
    use std::sync::{mpsc, Mutex};
    use std::time::Duration;
    use tauri::AppHandle;
    use tauri_plugin_global_shortcut::{Shortcut, ShortcutEvent, ShortcutState};

    const PORTAL_BUS: &str = "org.freedesktop.portal.Desktop";
    const PORTAL_PATH: &str = "/org/freedesktop/portal/desktop";
    const PORTAL_IFACE: &str = "org.freedesktop.portal.GlobalShortcuts";
    const REQUEST_IFACE: &str = "org.freedesktop.portal.Request";

    struct PortalState {
        connection: gio::DBusConnection,
        session_handle: String,
        last_bound: Vec<(Action, String)>,
    }

    static PORTAL: Mutex<Option<PortalState>> = Mutex::new(None);
    static TOKEN_COUNTER: AtomicU64 = AtomicU64::new(1);

    pub fn is_wayland_session() -> bool {
        if std::env::var_os("WAYLAND_DISPLAY").is_some() {
            return true;
        }
        std::env::var("XDG_SESSION_TYPE")
            .map(|value| value.eq_ignore_ascii_case("wayland"))
            .unwrap_or(false)
    }

    fn next_token(prefix: &str) -> String {
        let n = TOKEN_COUNTER.fetch_add(1, Ordering::Relaxed);
        format!("jesty_{prefix}_{}_{n}", std::process::id())
    }

    fn expected_request_path(
        connection: &gio::DBusConnection,
        token: &str,
    ) -> Result<String, String> {
        let unique = connection
            .unique_name()
            .ok_or_else(|| "session bus has no unique name".to_string())?;
        let sender = unique.as_str().trim_start_matches(':').replace('.', "_");
        Ok(format!(
            "/org/freedesktop/portal/desktop/request/{sender}/{token}"
        ))
    }

    fn call_portal_request(
        connection: &gio::DBusConnection,
        method: &str,
        params: &Variant,
        request_path: &str,
        timeout: Duration,
    ) -> Result<(u32, VariantDict), String> {
        let (tx, rx) = mpsc::channel();
        let tx = Mutex::new(Some(tx));
        let sub = connection.subscribe_to_signal(
            Some(PORTAL_BUS),
            Some(REQUEST_IFACE),
            Some("Response"),
            Some(request_path),
            None,
            gio::DBusSignalFlags::NONE,
            move |signal| {
                if let Some((code, results)) = signal.parameters.get::<(u32, Variant)>() {
                    if let Some(sender) = tx.lock().ok().and_then(|mut guard| guard.take()) {
                        let _ = sender.send((code, VariantDict::new(Some(&results))));
                    }
                }
            },
        );

        let call = connection.call_sync(
            Some(PORTAL_BUS),
            PORTAL_PATH,
            PORTAL_IFACE,
            method,
            Some(params),
            Some(VariantTy::new("(o)").expect("valid variant type")),
            gio::DBusCallFlags::NONE,
            5_000,
            None::<&gio::Cancellable>,
        );
        if let Err(error) = call {
            drop(sub);
            return Err(error.to_string());
        }

        let response = rx
            .recv_timeout(timeout)
            .map_err(|_| format!("{method} timed out waiting for desktop portal"))?;
        drop(sub);
        Ok(response)
    }

    fn open_session(app: &AppHandle) -> Result<PortalState, String> {
        // Tauri's GTK loop already pumps the default GLib MainContext on Linux,
        // so D-Bus signal callbacks registered below are delivered there.
        let connection = gio::bus_get_sync(gio::BusType::Session, None::<&gio::Cancellable>)
            .map_err(|error| error.to_string())?;

        let handle_token = next_token("create");
        let session_token = next_token("session");
        let request_path = expected_request_path(&connection, &handle_token)?;

        let options = VariantDict::new(None);
        options.insert("handle_token", handle_token.as_str());
        options.insert("session_handle_token", session_token.as_str());
        let params = Variant::tuple_from_iter([options.end()]);

        let (code, results) = call_portal_request(
            &connection,
            "CreateSession",
            &params,
            &request_path,
            Duration::from_secs(5),
        )?;
        if code != 0 {
            return Err(format!("CreateSession declined (code {code})"));
        }

        let session_handle = results
            .lookup_value("session_handle", None)
            .and_then(|value| value.str().map(str::to_owned))
            .ok_or_else(|| "portal returned no session_handle".to_string())?;

        let activated_app = app.clone();
        let activated_session = session_handle.clone();
        let activated_sub = connection.subscribe_to_signal(
            Some(PORTAL_BUS),
            Some(PORTAL_IFACE),
            Some("Activated"),
            Some(PORTAL_PATH),
            None,
            gio::DBusSignalFlags::NONE,
            move |signal| {
                if let Some((session, id, _ts, _opts)) =
                    signal
                        .parameters
                        .get::<(ObjectPath, String, u64, Variant)>()
                {
                    if session.as_str() == activated_session {
                        if let Some(action) = Action::from_id(&id) {
                            handle_shortcut(
                                &activated_app,
                                action,
                                ShortcutEvent {
                                    id: action as u32,
                                    state: ShortcutState::Pressed,
                                },
                            );
                        }
                    }
                }
            },
        );
        std::mem::forget(activated_sub);

        let deactivated_app = app.clone();
        let deactivated_session = session_handle.clone();
        let deactivated_sub = connection.subscribe_to_signal(
            Some(PORTAL_BUS),
            Some(PORTAL_IFACE),
            Some("Deactivated"),
            Some(PORTAL_PATH),
            None,
            gio::DBusSignalFlags::NONE,
            move |signal| {
                if let Some((session, id, _ts, _opts)) =
                    signal
                        .parameters
                        .get::<(ObjectPath, String, u64, Variant)>()
                {
                    if session.as_str() == deactivated_session {
                        if let Some(action) = Action::from_id(&id) {
                            handle_shortcut(
                                &deactivated_app,
                                action,
                                ShortcutEvent {
                                    id: action as u32,
                                    state: ShortcutState::Released,
                                },
                            );
                        }
                    }
                }
            },
        );
        std::mem::forget(deactivated_sub);

        Ok(PortalState {
            connection,
            session_handle,
            last_bound: Vec::new(),
        })
    }

    pub fn sync(
        app: &AppHandle,
        resolved: &[(Action, Shortcut)],
    ) -> Result<Vec<&'static str>, String> {
        let mut guard = PORTAL.lock().unwrap_or_else(|error| error.into_inner());
        if guard.is_none() {
            *guard = Some(open_session(app)?);
        }
        let state = guard.as_mut().expect("portal initialized");

        let desired: Vec<(Action, String)> = resolved
            .iter()
            .filter_map(|&(action, shortcut)| {
                format_xdg_trigger(shortcut).map(|trigger| (action, trigger))
            })
            .collect();

        if desired.is_empty() {
            state.last_bound.clear();
            return Ok(Vec::new());
        }

        if state.last_bound == desired {
            return Ok(desired.iter().map(|(action, _)| action.id()).collect());
        }

        let item_ty = VariantTy::new("(sa{sv})").expect("valid shortcut item type");
        let entries: Vec<Variant> = desired
            .iter()
            .map(|(action, trigger)| {
                let props = VariantDict::new(None);
                props.insert("description", action.label());
                props.insert("preferred_trigger", trigger.as_str());
                Variant::tuple_from_iter([Variant::from(action.id()), props.end()])
            })
            .collect();
        let shortcuts_array = Variant::array_from_iter_with_type(item_ty, entries);

        let handle_token = next_token("bind");
        let request_path = expected_request_path(&state.connection, &handle_token)?;
        let options = VariantDict::new(None);
        options.insert("handle_token", handle_token.as_str());
        let session_path = ObjectPath::try_from(state.session_handle.clone())
            .map_err(|error| error.to_string())?;
        let params = Variant::tuple_from_iter([
            Variant::from(session_path),
            shortcuts_array,
            Variant::from(""),
            options.end(),
        ]);

        let (code, _results) = call_portal_request(
            &state.connection,
            "BindShortcuts",
            &params,
            &request_path,
            Duration::from_secs(30),
        )?;
        if code != 0 {
            return Err(format!("BindShortcuts declined or cancelled (code {code})"));
        }

        state.last_bound = desired;
        Ok(state
            .last_bound
            .iter()
            .map(|(action, _)| action.id())
            .collect())
    }
}

fn repeat_generation(action: Action) -> &'static AtomicU64 {
    match action {
        Action::VolumeUp => &VOLUME_UP_GENERATION,
        _ => &VOLUME_DOWN_GENERATION,
    }
}

fn start_volume_repeat(app: &AppHandle, action: Action) {
    let generation = repeat_generation(action).fetch_add(1, Ordering::SeqCst) + 1;
    perform(app, action);
    let app = app.clone();
    thread::spawn(move || {
        for _ in 0..VOLUME_REPEAT_STEPS {
            thread::sleep(VOLUME_REPEAT_INTERVAL);
            if SUSPENDED.load(Ordering::SeqCst)
                || repeat_generation(action).load(Ordering::SeqCst) != generation
            {
                break;
            }
            perform(&app, action);
        }
    });
}

fn stop_volume_repeat(action: Action) {
    repeat_generation(action).fetch_add(1, Ordering::SeqCst);
}

/// Windows global hotkeys through a low-level keyboard hook. Unlike
/// `RegisterHotKey`, which some games and elevated fullscreen windows swallow,
/// `WH_KEYBOARD_LL` sees every key system-wide, so the configured shortcuts
/// keep working while a game has focus.
#[cfg(target_os = "windows")]
mod windows_hook {
    use super::*;
    use std::cell::RefCell;
    use windows::Win32::Foundation::{HINSTANCE, LPARAM, LRESULT, WPARAM};
    use windows::Win32::System::LibraryLoader::GetModuleHandleW;
    use windows::Win32::UI::Input::KeyboardAndMouse::*;
    use windows::Win32::UI::WindowsAndMessaging::{
        CallNextHookEx, DispatchMessageW, GetMessageW, SetWindowsHookExW, TranslateMessage,
        UnhookWindowsHookEx, HC_ACTION, KBDLLHOOKSTRUCT, MSG, WH_KEYBOARD_LL, WM_KEYDOWN, WM_KEYUP,
        WM_SYSKEYDOWN, WM_SYSKEYUP,
    };

    static APP: OnceLock<AppHandle> = OnceLock::new();

    thread_local! {
        static HELD: RefCell<HashSet<u16>> = RefCell::new(HashSet::new());
    }

    pub fn install(app: &AppHandle) {
        if APP.set(app.clone()).is_err() {
            return;
        }
        std::thread::spawn(|| unsafe {
            let module = GetModuleHandleW(None).ok();
            let hook = match SetWindowsHookExW(
                WH_KEYBOARD_LL,
                Some(keyboard_proc),
                module.map(|module| HINSTANCE(module.0)),
                0,
            ) {
                Ok(hook) => hook,
                Err(_) => return,
            };
            let mut message = MSG::default();
            while GetMessageW(&mut message, None, 0, 0).as_bool() {
                let _ = TranslateMessage(&message);
                DispatchMessageW(&message);
            }
            let _ = UnhookWindowsHookEx(hook);
        });
    }

    unsafe extern "system" fn keyboard_proc(code: i32, wparam: WPARAM, lparam: LPARAM) -> LRESULT {
        if code == HC_ACTION as i32 {
            let event = wparam.0 as u32;
            let keyboard = &*(lparam.0 as *const KBDLLHOOKSTRUCT);
            let vk = keyboard.vkCode as u16;
            if event == WM_KEYDOWN || event == WM_SYSKEYDOWN {
                let repeated = HELD.with(|held| !held.borrow_mut().insert(vk));
                if !repeated {
                    trigger_pressed(vk);
                }
            } else if event == WM_KEYUP || event == WM_SYSKEYUP {
                HELD.with(|held| {
                    held.borrow_mut().remove(&vk);
                });
                trigger_released(vk);
            }
        }
        CallNextHookEx(None, code, wparam, lparam)
    }

    fn trigger_pressed(vk: u16) {
        if SUSPENDED.load(Ordering::SeqCst) {
            return;
        }
        let Some(app) = APP.get().cloned() else {
            return;
        };
        let virtual_key = VIRTUAL_KEY(vk);
        // The overlay window is non-activating on Windows, so Esc never reaches
        // the webview unless an input has focus; close interactive mode here.
        if virtual_key == VK_ESCAPE && crate::overlay::interactive() {
            let handle = app.clone();
            let _ = app.run_on_main_thread(move || {
                let _ = crate::overlay::set_interactive(&handle, false);
            });
            return;
        }
        let bindings = LAST_BINDINGS
            .lock()
            .map(|bindings| bindings.clone())
            .unwrap_or_default();
        for (action, shortcut) in bindings {
            if code_to_vk(&shortcut.key) != Some(virtual_key) {
                continue;
            }
            if !modifiers_match(shortcut.mods) {
                continue;
            }
            match action {
                Action::VolumeUp | Action::VolumeDown => start_volume_repeat(&app, action),
                _ => perform(&app, action),
            }
            return;
        }
    }

    fn trigger_released(vk: u16) {
        let bindings = LAST_BINDINGS
            .lock()
            .map(|bindings| bindings.clone())
            .unwrap_or_default();
        let virtual_key = VIRTUAL_KEY(vk);
        for (action, shortcut) in bindings {
            if matches!(action, Action::VolumeUp | Action::VolumeDown)
                && code_to_vk(&shortcut.key) == Some(virtual_key)
            {
                stop_volume_repeat(action);
            }
        }
    }

    fn key_down(key: VIRTUAL_KEY) -> bool {
        unsafe { (GetAsyncKeyState(key.0 as i32) as u16 & 0x8000) != 0 }
    }

    fn modifiers_match(mods: Modifiers) -> bool {
        let want_ctrl = mods.contains(Modifiers::CONTROL);
        let want_alt = mods.contains(Modifiers::ALT);
        let want_shift = mods.contains(Modifiers::SHIFT);
        let want_meta = mods.intersects(Modifiers::SUPER | Modifiers::META);
        key_down(VK_CONTROL) == want_ctrl
            && key_down(VK_MENU) == want_alt
            && key_down(VK_SHIFT) == want_shift
            && (key_down(VK_LWIN) || key_down(VK_RWIN)) == want_meta
    }

    fn code_to_vk(key: &Code) -> Option<VIRTUAL_KEY> {
        Some(match key {
            Code::KeyA => VK_A,
            Code::KeyB => VK_B,
            Code::KeyC => VK_C,
            Code::KeyD => VK_D,
            Code::KeyE => VK_E,
            Code::KeyF => VK_F,
            Code::KeyG => VK_G,
            Code::KeyH => VK_H,
            Code::KeyI => VK_I,
            Code::KeyJ => VK_J,
            Code::KeyK => VK_K,
            Code::KeyL => VK_L,
            Code::KeyM => VK_M,
            Code::KeyN => VK_N,
            Code::KeyO => VK_O,
            Code::KeyP => VK_P,
            Code::KeyQ => VK_Q,
            Code::KeyR => VK_R,
            Code::KeyS => VK_S,
            Code::KeyT => VK_T,
            Code::KeyU => VK_U,
            Code::KeyV => VK_V,
            Code::KeyW => VK_W,
            Code::KeyX => VK_X,
            Code::KeyY => VK_Y,
            Code::KeyZ => VK_Z,
            Code::Digit0 => VK_0,
            Code::Digit1 => VK_1,
            Code::Digit2 => VK_2,
            Code::Digit3 => VK_3,
            Code::Digit4 => VK_4,
            Code::Digit5 => VK_5,
            Code::Digit6 => VK_6,
            Code::Digit7 => VK_7,
            Code::Digit8 => VK_8,
            Code::Digit9 => VK_9,
            Code::Equal => VK_OEM_PLUS,
            Code::Comma => VK_OEM_COMMA,
            Code::Minus => VK_OEM_MINUS,
            Code::Period => VK_OEM_PERIOD,
            Code::Semicolon => VK_OEM_1,
            Code::Slash => VK_OEM_2,
            Code::Backquote => VK_OEM_3,
            Code::BracketLeft => VK_OEM_4,
            Code::Backslash => VK_OEM_5,
            Code::BracketRight => VK_OEM_6,
            Code::Quote => VK_OEM_7,
            Code::Backspace => VK_BACK,
            Code::Tab => VK_TAB,
            Code::Space => VK_SPACE,
            Code::Enter => VK_RETURN,
            Code::CapsLock => VK_CAPITAL,
            Code::Escape => VK_ESCAPE,
            Code::PageUp => VK_PRIOR,
            Code::PageDown => VK_NEXT,
            Code::End => VK_END,
            Code::Home => VK_HOME,
            Code::ArrowLeft => VK_LEFT,
            Code::ArrowUp => VK_UP,
            Code::ArrowRight => VK_RIGHT,
            Code::ArrowDown => VK_DOWN,
            Code::PrintScreen => VK_SNAPSHOT,
            Code::Insert => VK_INSERT,
            Code::Delete => VK_DELETE,
            Code::F1 => VK_F1,
            Code::F2 => VK_F2,
            Code::F3 => VK_F3,
            Code::F4 => VK_F4,
            Code::F5 => VK_F5,
            Code::F6 => VK_F6,
            Code::F7 => VK_F7,
            Code::F8 => VK_F8,
            Code::F9 => VK_F9,
            Code::F10 => VK_F10,
            Code::F11 => VK_F11,
            Code::F12 => VK_F12,
            Code::F13 => VK_F13,
            Code::F14 => VK_F14,
            Code::F15 => VK_F15,
            Code::F16 => VK_F16,
            Code::F17 => VK_F17,
            Code::F18 => VK_F18,
            Code::F19 => VK_F19,
            Code::F20 => VK_F20,
            Code::F21 => VK_F21,
            Code::F22 => VK_F22,
            Code::F23 => VK_F23,
            Code::F24 => VK_F24,
            Code::NumLock => VK_NUMLOCK,
            Code::Numpad0 => VK_NUMPAD0,
            Code::Numpad1 => VK_NUMPAD1,
            Code::Numpad2 => VK_NUMPAD2,
            Code::Numpad3 => VK_NUMPAD3,
            Code::Numpad4 => VK_NUMPAD4,
            Code::Numpad5 => VK_NUMPAD5,
            Code::Numpad6 => VK_NUMPAD6,
            Code::Numpad7 => VK_NUMPAD7,
            Code::Numpad8 => VK_NUMPAD8,
            Code::Numpad9 => VK_NUMPAD9,
            Code::NumpadAdd => VK_ADD,
            Code::NumpadDecimal => VK_DECIMAL,
            Code::NumpadDivide => VK_DIVIDE,
            Code::NumpadEnter => VK_RETURN,
            Code::NumpadMultiply => VK_MULTIPLY,
            Code::NumpadSubtract => VK_SUBTRACT,
            Code::ScrollLock => VK_SCROLL,
            Code::AudioVolumeDown => VK_VOLUME_DOWN,
            Code::AudioVolumeUp => VK_VOLUME_UP,
            Code::AudioVolumeMute => VK_VOLUME_MUTE,
            Code::MediaPlay => VK_PLAY,
            Code::MediaPause => VK_PAUSE,
            Code::MediaPlayPause => VK_MEDIA_PLAY_PAUSE,
            Code::MediaStop => VK_MEDIA_STOP,
            Code::MediaTrackNext => VK_MEDIA_NEXT_TRACK,
            Code::MediaTrackPrevious => VK_MEDIA_PREV_TRACK,
            Code::Pause => VK_PAUSE,
            _ => return None,
        })
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn bindings(value: Value) -> Map<String, Value> {
        value.as_object().cloned().expect("object")
    }

    #[test]
    fn parses_w3c_keyboard_codes_for_global_shortcuts() {
        assert_eq!(parse_code("F8"), Some(Code::F8));
        assert_eq!(parse_code("KeyP"), Some(Code::KeyP));
        assert_eq!(parse_code("Digit1"), Some(Code::Digit1));
        assert_eq!(parse_code("MediaTrackNext"), Some(Code::MediaTrackNext));
        assert_eq!(parse_code("AudioVolumeUp"), Some(Code::AudioVolumeUp));
        assert_eq!(parse_code("Numpad0"), Some(Code::Numpad0));
        assert_eq!(parse_code("ArrowUp"), Some(Code::ArrowUp));
    }

    #[test]
    fn parses_modifier_chords_without_allowing_bad_tokens() {
        assert_eq!(
            parse_shortcut("Ctrl+Shift+KeyP"),
            Some((Some(Modifiers::CONTROL | Modifiers::SHIFT), Code::KeyP))
        );
        assert_eq!(
            parse_shortcut("Meta+Alt+Digit1"),
            Some((Some(Modifiers::META | Modifiers::ALT), Code::Digit1))
        );
        assert_eq!(parse_shortcut("KeyP"), Some((None, Code::KeyP)));
        assert_eq!(parse_shortcut("Ctrl+Ctrl+KeyP"), None);
        assert_eq!(parse_shortcut("Hyper+KeyP"), None);
        assert_eq!(parse_shortcut("+KeyP"), None);
        assert_eq!(parse_shortcut("Ctrl+"), None);
        assert_eq!(parse_shortcut("Ctrl+KeyP+Alt"), None);
        assert_eq!(parse_shortcut("Ctrl+ShiftLeft"), None);
    }

    #[test]
    fn rejects_invalid_and_reserved_shortcut_codes() {
        assert_eq!(parse_code(""), None);
        assert_eq!(parse_code("not a key"), None);
        assert_eq!(parse_code("UnknownKey"), None);
        assert_eq!(parse_code("ShiftLeft"), None);
        assert_eq!(parse_code("Escape"), None);
        assert_eq!(parse_code("Space"), None);
        assert_eq!(parse_code("Unidentified"), None);
    }

    #[test]
    fn resolves_actions_and_ignores_duplicates_and_disabled_bindings() {
        let (resolved, errors) = resolve_bindings(&bindings(json!({
            "playPause": "F8",
            "previous": "F7",
            "next": "F8",
            "toggleOverlay": null,
            "volumeUp": "NotAKey",
            "volumeDown": "F10",
        })));

        let ids: Vec<&str> = resolved.iter().map(|(action, _)| action.id()).collect();
        assert_eq!(ids, vec!["playPause", "previous", "volumeDown"]);
        assert_eq!(resolved[2].1.key, Code::F10);
        assert_eq!(errors.len(), 2);
        assert_eq!(errors[0]["action"], "next");
        assert_eq!(errors[1]["action"], "volumeUp");
    }

    #[test]
    fn maps_actions_to_media_events() {
        assert_eq!(Action::PlayPause.media_event(), Some("toggle"));
        assert_eq!(Action::Previous.media_event(), Some("previous"));
        assert_eq!(Action::Next.media_event(), Some("next"));
        assert_eq!(Action::VolumeUp.media_event(), Some("volumeUp"));
        assert_eq!(Action::VolumeDown.media_event(), Some("volumeDown"));
        assert_eq!(Action::ToggleOverlay.media_event(), None);
        for action in Action::ALL {
            assert_eq!(Action::from_id(action.id()), Some(action));
            assert!(!action.label().is_empty());
        }
        assert_eq!(Action::from_id("unknown"), None);
    }

    #[test]
    fn formats_xdg_portal_shortcut_triggers() {
        let (mods, code) = parse_shortcut("Ctrl+Shift+KeyP").unwrap();
        assert_eq!(
            format_xdg_trigger(Shortcut::new(mods, code)).as_deref(),
            Some("CTRL+SHIFT+p")
        );
        let (mods, code) = parse_shortcut("Meta+Alt+Digit1").unwrap();
        assert_eq!(
            format_xdg_trigger(Shortcut::new(mods, code)).as_deref(),
            Some("ALT+LOGO+1")
        );
        let (mods, code) = parse_shortcut("F8").unwrap();
        assert_eq!(
            format_xdg_trigger(Shortcut::new(mods, code)).as_deref(),
            Some("F8")
        );
        let (mods, code) = parse_shortcut("MediaTrackNext").unwrap();
        assert_eq!(
            format_xdg_trigger(Shortcut::new(mods, code)).as_deref(),
            Some("XF86AudioNext")
        );
    }
}
