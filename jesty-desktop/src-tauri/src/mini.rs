//! The small always-on-top mini player window.
//!
//! It loads the same UI origin with `?mini=1`, so it shares the login/session
//! storage and can talk to the main window over `BroadcastChannel`. Position is
//! stored in the app config directory and restored on the next launch; closing
//! the window only hides it so reopening keeps its state and place.

use serde::Deserialize;
use std::fs;
use std::path::PathBuf;
use std::sync::mpsc::{self, RecvTimeoutError};
use std::sync::OnceLock;
use std::thread;
use std::time::Duration;
use tauri::{
    AppHandle, LogicalSize, Manager, PhysicalPosition, WebviewUrl, WebviewWindow,
    WebviewWindowBuilder, WindowEvent,
};

const MINI_WIDTH: f64 = 380.0;
const MINI_HEIGHT: f64 = 116.0;
const MINI_MIN_WIDTH: f64 = 320.0;
const MINI_MAX_WIDTH: f64 = 600.0;
const MINI_MIN_HEIGHT: f64 = 112.0;
const MINI_MAX_HEIGHT: f64 = 780.0;

static UI_BASE_URL: OnceLock<String> = OnceLock::new();

#[derive(Deserialize)]
struct SavedPosition {
    x: i32,
    y: i32,
}

pub fn init(base_url: &str) {
    let _ = UI_BASE_URL.set(base_url.trim_end_matches('/').to_string());
}

/// Shows or hides the mini player, creating it on first use.
pub fn toggle(app: &AppHandle) -> Result<bool, String> {
    if let Some(window) = app.get_webview_window("mini") {
        let visible = window.is_visible().unwrap_or(false);
        if visible {
            window.hide().map_err(|error| error.to_string())?;
            return Ok(false);
        }

        window.show().map_err(|error| error.to_string())?;
        let _ = window.set_focus();
        return Ok(true);
    }

    create_window(app)?;
    Ok(true)
}

pub fn resize(app: &AppHandle, width: f64, height: f64) {
    let Some(window) = app.get_webview_window("mini") else {
        return;
    };
    if !width.is_finite() || !height.is_finite() {
        return;
    }
    let width = width.clamp(MINI_MIN_WIDTH, MINI_MAX_WIDTH);
    let height = height.clamp(MINI_MIN_HEIGHT, MINI_MAX_HEIGHT);
    let _ = window.set_size(LogicalSize::new(width, height));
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
    let mini_url = mini_window_url(&base_url)
        .parse::<tauri::Url>()
        .map_err(|error| error.to_string())?;

    let window = WebviewWindowBuilder::new(app, "mini", WebviewUrl::External(mini_url))
        .title("Jesty mini player")
        .inner_size(MINI_WIDTH, MINI_HEIGHT)
        .decorations(false)
        .always_on_top(true)
        .skip_taskbar(true)
        .maximizable(false)
        .minimizable(false)
        .resizable(false)
        .shadow(true)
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

    // Moved fires for every pixel while dragging; debounce the disk write so
    // the window itself stays smooth, while still saving the final position.
    let (position_tx, position_rx) = mpsc::channel::<(i32, i32)>();
    let saver_app = app.clone();
    thread::spawn(move || {
        while let Ok(mut pending) = position_rx.recv() {
            loop {
                match position_rx.recv_timeout(Duration::from_millis(250)) {
                    Ok(next) => pending = next,
                    Err(RecvTimeoutError::Timeout) => {
                        save_position(&saver_app, pending.0, pending.1);
                        break;
                    }
                    Err(RecvTimeoutError::Disconnected) => {
                        save_position(&saver_app, pending.0, pending.1);
                        return;
                    }
                }
            }
        }
    });

    let event_window = window.clone();
    window.on_window_event(move |event| match event {
        WindowEvent::CloseRequested { api, .. } => {
            api.prevent_close();
            let _ = event_window.hide();
        }
        WindowEvent::Moved(position) => {
            let _ = position_tx.send((position.x, position.y));
        }
        _ => {}
    });

    apply_saved_position(app, &window);
    Ok(())
}

fn mini_window_url(base_url: &str) -> String {
    format!("{}/?mini=1", base_url.trim_end_matches('/'))
}

fn position_path(app: &AppHandle) -> Option<PathBuf> {
    app.path()
        .app_config_dir()
        .ok()
        .map(|directory| directory.join("mini-player.json"))
}

fn save_position(app: &AppHandle, x: i32, y: i32) {
    let Some(path) = position_path(app) else {
        return;
    };
    if let Some(parent) = path.parent() {
        let _ = fs::create_dir_all(parent);
    }
    let body = serde_json::json!({ "x": x, "y": y });
    let _ = fs::write(path, body.to_string());
}

fn read_position(app: &AppHandle) -> Option<SavedPosition> {
    let path = position_path(app)?;
    let raw = fs::read_to_string(path).ok()?;
    serde_json::from_str(&raw).ok()
}

fn apply_saved_position(app: &AppHandle, window: &WebviewWindow) {
    let Some(saved) = read_position(app) else {
        default_position(window);
        return;
    };

    let on_screen = window
        .available_monitors()
        .map(|monitors| {
            monitors.iter().any(|monitor| {
                let origin = monitor.position();
                let size = monitor.size();
                saved.x >= origin.x
                    && saved.y >= origin.y
                    && saved.x < origin.x + size.width as i32
                    && saved.y < origin.y + size.height as i32
            })
        })
        .unwrap_or(true);

    let (x, y) = if on_screen {
        (saved.x, saved.y)
    } else {
        match window.primary_monitor() {
            Ok(Some(monitor)) => {
                let origin = monitor.position();
                let size = monitor.size();
                let max_x = origin.x + (size.width as i32 - MINI_WIDTH as i32).max(0);
                let max_y = origin.y + (size.height as i32 - MINI_HEIGHT as i32).max(0);
                (
                    saved.x.clamp(origin.x, max_x),
                    saved.y.clamp(origin.y, max_y),
                )
            }
            _ => (saved.x, saved.y),
        }
    };

    let _ = window.set_position(PhysicalPosition::new(x, y));
}

fn default_position(window: &WebviewWindow) {
    if let Ok(Some(monitor)) = window.primary_monitor() {
        let origin = monitor.position();
        let size = monitor.size();
        let x = origin.x + size.width as i32 - MINI_WIDTH as i32 - 24;
        let y = origin.y + 48;
        let _ = window.set_position(PhysicalPosition::new(x, y));
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn builds_the_mini_query_url_without_double_slashes() {
        assert_eq!(
            mini_window_url("http://127.0.0.1:43117"),
            "http://127.0.0.1:43117/?mini=1"
        );
        assert_eq!(
            mini_window_url("http://localhost:5173/"),
            "http://localhost:5173/?mini=1"
        );
    }
}
