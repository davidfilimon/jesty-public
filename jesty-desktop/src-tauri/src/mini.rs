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
use std::sync::{Mutex, OnceLock};
use std::thread;
use std::time::Duration;
use tauri::{
    AppHandle, LogicalSize, Manager, PhysicalPosition, PhysicalSize, WebviewUrl, WebviewWindow,
    WebviewWindowBuilder, WindowEvent,
};

const MINI_WIDTH: f64 = 380.0;
const MINI_HEIGHT: f64 = 116.0;
const MINI_MIN_WIDTH: f64 = 320.0;
const MINI_MAX_WIDTH: f64 = 600.0;
const MINI_MIN_HEIGHT: f64 = 112.0;
const MINI_MAX_HEIGHT: f64 = 780.0;

static UI_BASE_URL: OnceLock<String> = OnceLock::new();
static RESIZE_LOCK: Mutex<()> = Mutex::new(());
static PANEL_PLACEMENT: Mutex<Placement> = Mutex::new(Placement::Down);

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
enum Placement {
    Down,
    Up,
}

impl Placement {
    fn as_str(self) -> &'static str {
        match self {
            Placement::Down => "down",
            Placement::Up => "up",
        }
    }
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
struct WindowPlacement {
    x: i32,
    y: i32,
    placement: Placement,
}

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

pub fn resize(app: &AppHandle, width: f64, height: f64) -> &'static str {
    let Some(window) = app.get_webview_window("mini") else {
        return Placement::Down.as_str();
    };
    if !width.is_finite() || !height.is_finite() {
        return Placement::Down.as_str();
    }
    let width = width.clamp(MINI_MIN_WIDTH, MINI_MAX_WIDTH);
    let height = height.clamp(MINI_MIN_HEIGHT, MINI_MAX_HEIGHT);

    // Serialize resizes so two quick panel changes cannot disagree about the
    // direction the window is growing in.
    let _resize_guard = RESIZE_LOCK
        .lock()
        .unwrap_or_else(|error| error.into_inner());
    let preferred = *PANEL_PLACEMENT
        .lock()
        .unwrap_or_else(|error| error.into_inner());

    let scale = window.scale_factor().unwrap_or(1.0).max(0.0);
    let scale = if scale > 0.0 { scale } else { 1.0 };
    let desired_width = logical_to_physical(width, scale);
    let desired_height = logical_to_physical(height, scale);
    let collapsed_height = logical_to_physical(MINI_HEIGHT, scale);
    let current_position = window
        .outer_position()
        .unwrap_or_else(|_| PhysicalPosition::new(0, 0));
    let current_size = window
        .outer_size()
        .unwrap_or_else(|_| PhysicalSize::new(desired_width, desired_height));

    let monitor = window
        .current_monitor()
        .ok()
        .flatten()
        .or_else(|| window.primary_monitor().ok().flatten());

    let result = match monitor {
        Some(monitor) => {
            let work_area = monitor.work_area();
            place_window(
                (current_position.x, current_position.y),
                (current_size.width, current_size.height),
                (desired_width, desired_height),
                (
                    work_area.position.x,
                    work_area.position.y,
                    work_area.size.width,
                    work_area.size.height,
                ),
                preferred,
                collapsed_height,
            )
        }
        None => WindowPlacement {
            x: current_position.x,
            y: if preferred == Placement::Up && desired_height < current_size.height {
                current_position.y + current_size.height as i32 - desired_height as i32
            } else {
                current_position.y
            },
            placement: if desired_height <= collapsed_height {
                Placement::Down
            } else {
                preferred
            },
        },
    };

    let next_placement = if desired_height <= collapsed_height {
        Placement::Down
    } else {
        result.placement
    };
    *PANEL_PLACEMENT
        .lock()
        .unwrap_or_else(|error| error.into_inner()) = next_placement;

    let _ = window.set_size(LogicalSize::new(width, height));
    let _ = window.set_position(PhysicalPosition::new(result.x, result.y));
    result.placement.as_str()
}

fn logical_to_physical(value: f64, scale: f64) -> u32 {
    (value * scale).round().max(1.0) as u32
}

/// Keeps the collapsed bar's top or bottom edge fixed while a panel opens.
/// When there is no room below the current bar, the panel opens upward and
/// the window moves up so the bar itself stays where the user placed it.
fn place_window(
    position: (i32, i32),
    current_size: (u32, u32),
    desired_size: (u32, u32),
    work_area: (i32, i32, u32, u32),
    preferred: Placement,
    collapsed_height: u32,
) -> WindowPlacement {
    let x = position.0 as i64;
    let y = position.1 as i64;
    let current_height = current_size.1 as i64;
    let desired_width = desired_size.0 as i64;
    let desired_height = desired_size.1 as i64;
    let work_left = work_area.0 as i64;
    let work_top = work_area.1 as i64;
    let work_right = work_left + work_area.2 as i64;
    let work_bottom = work_top + work_area.3 as i64;

    let max_x = (work_right - desired_width).max(work_left);
    let x = x.clamp(work_left, max_x);
    let min_y = work_top;
    let max_y = (work_bottom - desired_height).max(work_top);

    if desired_height <= collapsed_height as i64 {
        let y = if preferred == Placement::Up {
            y + current_height - desired_height
        } else {
            y
        };
        return WindowPlacement {
            x: x as i32,
            y: y.clamp(min_y, max_y) as i32,
            placement: Placement::Down,
        };
    }

    let down_y = y;
    let down_fits = down_y >= work_top && down_y + desired_height <= work_bottom;
    let up_y = y + current_height - desired_height;
    let up_fits = up_y >= work_top && up_y + desired_height <= work_bottom;

    let chosen = match preferred {
        Placement::Down if down_fits => Some((down_y, Placement::Down)),
        Placement::Down if up_fits => Some((up_y, Placement::Up)),
        Placement::Up if up_fits => Some((up_y, Placement::Up)),
        Placement::Up if down_fits => Some((down_y, Placement::Down)),
        _ => None,
    };

    let (new_y, placement) = chosen.unwrap_or_else(|| {
        let space_below = work_bottom - (y + current_height);
        let space_above = y - work_top;
        if space_below >= space_above {
            (
                (work_bottom - desired_height).max(work_top),
                Placement::Down,
            )
        } else {
            (work_top, Placement::Up)
        }
    });

    WindowPlacement {
        x: x as i32,
        y: new_y.clamp(min_y, max_y) as i32,
        placement,
    }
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
        WindowEvent::Focused(false) => {
            // WKWebView does not always deliver a DOM blur when another window
            // or the desktop takes focus; let the UI close its volume popover.
            let _ = event_window.eval("window.dispatchEvent(new Event('blur'))");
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

    #[test]
    fn opens_panels_down_when_there_is_room_below() {
        let result = place_window(
            (1200, 100),
            (380, 116),
            (380, 560),
            (0, 0, 1920, 1080),
            Placement::Down,
            116,
        );
        assert_eq!(result.y, 100);
        assert_eq!(result.placement, Placement::Down);
    }

    #[test]
    fn opens_panels_up_and_keeps_the_bar_position_near_the_bottom() {
        let result = place_window(
            (1200, 900),
            (380, 116),
            (380, 560),
            (0, 0, 1920, 1080),
            Placement::Down,
            116,
        );
        assert_eq!(result.y, 456);
        assert_eq!(result.placement, Placement::Up);

        // Closing the panel returns the collapsed bar to its original y.
        let collapsed = place_window(
            (result.x, result.y),
            (380, 560),
            (380, 116),
            (0, 0, 1920, 1080),
            result.placement,
            116,
        );
        assert_eq!(collapsed.y, 900);
        assert_eq!(collapsed.placement, Placement::Down);
    }

    #[test]
    fn flips_back_down_when_an_upward_panel_is_dragged_to_the_top() {
        let result = place_window(
            (100, 0),
            (380, 300),
            (380, 500),
            (0, 0, 1920, 1080),
            Placement::Up,
            116,
        );
        assert_eq!(result.y, 0);
        assert_eq!(result.placement, Placement::Down);
    }

    #[test]
    fn keeps_the_expanded_window_inside_the_work_area() {
        let result = place_window(
            (100, 250),
            (380, 116),
            (380, 560),
            (0, 0, 800, 600),
            Placement::Down,
            116,
        );
        assert_eq!(result.y, 0);
        assert_eq!(result.placement, Placement::Up);
        assert!(result.y + 560 <= 600);
    }
}
