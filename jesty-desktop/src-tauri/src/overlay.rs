//! Always-on-top, click-through HUD for desktop playback.
//!
//! The window is transparent and ignores cursor events while passive, so it
//! floats over games/apps without stealing focus. Pressing the global
//! `Alt+Shift+J` shortcut makes it interactive (play/pause, next, volume,
//! seek); `Esc`, the same shortcut or losing focus returns it to click-through.

use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::OnceLock;
use tauri::{
    AppHandle, Manager, PhysicalPosition, WebviewUrl, WebviewWindow, WebviewWindowBuilder,
};

const OVERLAY_LABEL: &str = "overlay";
// Matches the mini player's compact footprint so the two desktop surfaces feel
// like the same family.
const OVERLAY_WIDTH: f64 = 380.0;
const OVERLAY_HEIGHT: f64 = 116.0;

static UI_BASE_URL: OnceLock<String> = OnceLock::new();
static INTERACTIVE: AtomicBool = AtomicBool::new(false);

pub fn init(base_url: &str) {
    let _ = UI_BASE_URL.set(base_url.trim_end_matches('/').to_string());
}

/// Shows or hides the HUD. It always starts in passive, click-through mode.
pub fn toggle(app: &AppHandle) -> Result<bool, String> {
    if let Some(window) = app.get_webview_window(OVERLAY_LABEL) {
        let visible = window.is_visible().unwrap_or(false);
        if visible {
            set_interactive(app, false)?;
            window.hide().map_err(|error| error.to_string())?;
            return Ok(false);
        }

        window.show().map_err(|error| error.to_string())?;
        place_top_right(&window);
        set_interactive(app, false)?;
        return Ok(true);
    }

    create_window(app)?;
    Ok(true)
}

/// Toggles the interactive mode from the global hotkey. If the HUD is hidden,
/// this shows it already interactive.
pub fn toggle_interactive(app: &AppHandle) -> Result<bool, String> {
    let Some(window) = app.get_webview_window(OVERLAY_LABEL) else {
        create_window(app)?;
        set_interactive(app, true)?;
        return Ok(true);
    };

    if !window.is_visible().unwrap_or(false) {
        window.show().map_err(|error| error.to_string())?;
        place_top_right(&window);
    }

    let next = !INTERACTIVE.load(Ordering::SeqCst);
    set_interactive(app, next)?;
    Ok(next)
}

pub fn interactive() -> bool {
    INTERACTIVE.load(Ordering::SeqCst)
}

pub fn set_interactive(app: &AppHandle, interactive: bool) -> Result<bool, String> {
    let Some(window) = app.get_webview_window(OVERLAY_LABEL) else {
        return Err("the overlay window has not been created yet".to_string());
    };

    INTERACTIVE.store(interactive, Ordering::SeqCst);
    window
        .set_ignore_cursor_events(!interactive)
        .map_err(|error| error.to_string())?;
    if interactive {
        let _ = window.show();
        let _ = window.set_focus();
    }
    let mode = if interactive { "true" } else { "false" };
    let _ = window.eval(&format!(
        "window.__jestyOverlayMode&&window.__jestyOverlayMode({mode})"
    ));
    Ok(interactive)
}

fn create_window(app: &AppHandle) -> Result<(), String> {
    let base_url = UI_BASE_URL
        .get()
        .cloned()
        .ok_or_else(|| "the UI URL is not ready yet".to_string())?;
    let parsed = base_url
        .parse::<tauri::Url>()
        .map_err(|error| error.to_string())?;
    let allowed_origin = (
        parsed.scheme().to_string(),
        parsed.host_str().unwrap_or("").to_string(),
        parsed.port_or_known_default(),
    );
    let overlay_url = format!("{base_url}/?overlay=1")
        .parse::<tauri::Url>()
        .map_err(|error| error.to_string())?;

    let window = WebviewWindowBuilder::new(app, OVERLAY_LABEL, WebviewUrl::External(overlay_url))
        .title("Jesty overlay")
        .inner_size(OVERLAY_WIDTH, OVERLAY_HEIGHT)
        .transparent(true)
        .decorations(false)
        .always_on_top(true)
        .skip_taskbar(true)
        .visible_on_all_workspaces(true)
        .shadow(false)
        .maximizable(false)
        .minimizable(false)
        .resizable(false)
        .initialization_script(crate::default_server_script(false, crate::offline_token()))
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
        .on_new_window(|url, _features| {
            crate::open_external_url(url.as_str());
            tauri::webview::NewWindowResponse::Deny
        })
        .build()
        .map_err(|error| error.to_string())?;

    let _ = window.set_ignore_cursor_events(true);
    place_top_right(&window);

    let app_handle = app.clone();
    let event_window = window.clone();
    window.on_window_event(move |event| match event {
        tauri::WindowEvent::CloseRequested { api, .. } => {
            api.prevent_close();
            INTERACTIVE.store(false, Ordering::SeqCst);
            let _ = event_window.set_ignore_cursor_events(true);
            let _ = event_window.hide();
        }
        tauri::WindowEvent::Focused(false) => {
            if INTERACTIVE.swap(false, Ordering::SeqCst) {
                let _ = event_window.set_ignore_cursor_events(true);
                let _ = event_window
                    .eval("window.__jestyOverlayMode&&window.__jestyOverlayMode(false)");
            }
            let _ = &app_handle;
        }
        _ => {}
    });

    Ok(())
}

fn place_top_right(window: &WebviewWindow) {
    let Some(monitor) = window
        .primary_monitor()
        .ok()
        .flatten()
        .or_else(|| window.current_monitor().ok().flatten())
    else {
        return;
    };
    let work_area = monitor.work_area();
    let scale = window.scale_factor().unwrap_or(1.0).max(0.1);
    let width = (OVERLAY_WIDTH * scale).round() as i32;
    let margin = (16.0 * scale).round() as i32;
    let x = work_area.position.x + work_area.size.width as i32 - width - margin;
    let y = work_area.position.y + margin;
    let _ = window.set_position(PhysicalPosition::new(
        x.max(work_area.position.x),
        y.max(work_area.position.y),
    ));
}
