//! Always-on-top, click-through HUD for desktop playback.
//!
//! The window ignores cursor events while passive, so it floats over games/apps
//! without stealing focus. Pressing the global `Alt+Shift+J` shortcut makes it
//! interactive (the full player surface); `Esc`, the same shortcut or losing focus
//! returns it to the click-through card. When going back to passive, the card
//! snaps independently to whichever screen edges it is close to: it sticks to
//! the bottom edge without jumping to a corner, and only docks against both
//! edges (corner) when it touches both or was dragged off-screen.

use serde::Deserialize;
use std::fs;
use std::path::PathBuf;
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Mutex, OnceLock};
use tauri::{
    AppHandle, LogicalSize, Manager, PhysicalPosition, WebviewUrl, WebviewWindow,
    WebviewWindowBuilder,
};

const OVERLAY_LABEL: &str = "overlay";
// Interactive mode matches the compact player footprint; the passive
// click-through HUD is roughly half that size and shows only cover, title and
// progress.
const INTERACTIVE_WIDTH: f64 = 380.0;
const INTERACTIVE_HEIGHT: f64 = 116.0;
const PASSIVE_WIDTH: f64 = 196.0;
const PASSIVE_HEIGHT: f64 = 64.0;
const PLAYER_MIN_WIDTH: f64 = 320.0;
const PLAYER_MAX_WIDTH: f64 = 600.0;
const PLAYER_MIN_HEIGHT: f64 = 112.0;
const PLAYER_MAX_HEIGHT: f64 = 780.0;
// Snapped edges sit flush against the screen edge.
const EDGE_MARGIN: f64 = 0.0;
// How close (logical px) a window must be to an edge to stick to it.
const SNAP_THRESHOLD: f64 = 48.0;

/// Per-axis docking. `Start`/`End` stick to the left/top or right/bottom edge
/// respectively; `Free` keeps the window's own coordinate on that axis.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
enum Axis {
    Start,
    Free,
    End,
}

impl Axis {
    fn as_i8(self) -> i8 {
        match self {
            Axis::Start => -1,
            Axis::Free => 0,
            Axis::End => 1,
        }
    }

    fn from_i8(value: i8) -> Self {
        match value {
            -1 => Axis::Start,
            1 => Axis::End,
            _ => Axis::Free,
        }
    }
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
struct Dock {
    horizontal: Axis,
    vertical: Axis,
    // Physical position used when an axis is `Free`.
    x: i32,
    y: i32,
}

const DEFAULT_DOCK: Dock = Dock {
    horizontal: Axis::End,
    vertical: Axis::Start,
    x: 0,
    y: 0,
};

#[derive(Deserialize, Default)]
struct SavedDock {
    #[serde(default)]
    horizontal: Option<i8>,
    #[serde(default)]
    vertical: Option<i8>,
    #[serde(default)]
    x: Option<i32>,
    #[serde(default)]
    y: Option<i32>,
    // Older saved format stored only the corner.
    #[serde(default)]
    right: Option<bool>,
    #[serde(default)]
    bottom: Option<bool>,
}

/// Panel direction kept across resizes so opening then closing a panel returns
/// the bar to the screen edge it started from.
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

static UI_BASE_URL: OnceLock<String> = OnceLock::new();
static INTERACTIVE: AtomicBool = AtomicBool::new(false);
static RESIZE_LOCK: Mutex<()> = Mutex::new(());
static PANEL_PLACEMENT: Mutex<Placement> = Mutex::new(Placement::Down);
static DOCK: Mutex<Dock> = Mutex::new(DEFAULT_DOCK);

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
        place_docked(&window, PASSIVE_WIDTH, PASSIVE_HEIGHT, current_dock());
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
        place_docked(&window, PASSIVE_WIDTH, PASSIVE_HEIGHT, current_dock());
    }

    let next = !INTERACTIVE.load(Ordering::SeqCst);
    set_interactive(app, next)?;
    Ok(next)
}

pub fn interactive() -> bool {
    INTERACTIVE.load(Ordering::SeqCst)
}

pub fn visible(app: &AppHandle) -> bool {
    app.get_webview_window(OVERLAY_LABEL)
        .and_then(|window| window.is_visible().ok())
        .unwrap_or(false)
}

/// Settings toggle: show the HUD in passive mode or hide it entirely.
/// Enables or disables OS window focus for the overlay. On Windows the window
/// is normally `WS_EX_NOACTIVATE`, so mouse controls work while the game keeps
/// focus; enabling this for text inputs lets the user type to search.
pub fn set_focusable(app: &AppHandle, focusable: bool) -> Result<(), String> {
    let Some(window) = app.get_webview_window(OVERLAY_LABEL) else {
        return Ok(());
    };
    #[cfg(target_os = "windows")]
    {
        window
            .set_focusable(focusable)
            .map_err(|error| error.to_string())?;
        if focusable {
            let _ = window.show();
            let _ = window.set_focus();
        }
    }
    #[cfg(not(target_os = "windows"))]
    let _ = (window, focusable);
    Ok(())
}

pub fn set_visible(app: &AppHandle, visible: bool) -> Result<bool, String> {
    if !visible {
        if let Some(window) = app.get_webview_window(OVERLAY_LABEL) {
            set_interactive(app, false)?;
            window.hide().map_err(|error| error.to_string())?;
        }
        return Ok(false);
    }

    if let Some(window) = app.get_webview_window(OVERLAY_LABEL) {
        let was_visible = window.is_visible().unwrap_or(false);
        window.show().map_err(|error| error.to_string())?;
        if !was_visible {
            place_docked(&window, PASSIVE_WIDTH, PASSIVE_HEIGHT, current_dock());
        }
        set_interactive(app, false)?;
        return Ok(true);
    }

    create_window(app)?;
    Ok(true)
}

pub fn set_interactive(app: &AppHandle, interactive: bool) -> Result<bool, String> {
    let Some(window) = app.get_webview_window(OVERLAY_LABEL) else {
        return Err("the overlay window has not been created yet".to_string());
    };

    INTERACTIVE.store(interactive, Ordering::SeqCst);
    if !interactive {
        *PANEL_PLACEMENT
            .lock()
            .unwrap_or_else(|error| error.into_inner()) = Placement::Down;
    }
    resize_overlay(&window, interactive)?;
    window
        .set_ignore_cursor_events(!interactive)
        .map_err(|error| error.to_string())?;
    if interactive {
        let _ = window.show();
        // Keep the HUD above the Windows taskbar while interactive.
        let _ = window.set_always_on_top(true);
        // Windows keeps the overlay non-activating so clicking it over a game
        // does not alt-tab; keyboard focus is granted only while typing in a
        // text field (set_focusable).
        #[cfg(not(target_os = "windows"))]
        let _ = window.set_focus();
    } else {
        #[cfg(target_os = "windows")]
        let _ = window.set_focusable(false);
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

    let builder = WebviewWindowBuilder::new(app, OVERLAY_LABEL, WebviewUrl::External(overlay_url))
        .title("Jesty overlay")
        .inner_size(PASSIVE_WIDTH, PASSIVE_HEIGHT)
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
        });
    // Keep clicks from activating the window over a game on Windows.
    #[cfg(target_os = "windows")]
    let builder = builder.focusable(false);
    let window = builder.build().map_err(|error| error.to_string())?;

    let _ = window.set_ignore_cursor_events(true);
    let dock = load_dock(app);
    *DOCK.lock().unwrap_or_else(|error| error.into_inner()) = dock;
    place_docked(&window, PASSIVE_WIDTH, PASSIVE_HEIGHT, dock);
    #[cfg(target_os = "windows")]
    windows_watcher::start(app);

    let event_window = window.clone();
    window.on_window_event(move |event| match event {
        tauri::WindowEvent::CloseRequested { api, .. } => {
            api.prevent_close();
            INTERACTIVE.store(false, Ordering::SeqCst);
            let _ = resize_overlay(&event_window, false);
            #[cfg(target_os = "windows")]
            let _ = event_window.set_focusable(false);
            let _ = event_window.set_ignore_cursor_events(true);
            let _ = event_window.hide();
        }
        tauri::WindowEvent::Focused(false) => {
            if INTERACTIVE.swap(false, Ordering::SeqCst) {
                *PANEL_PLACEMENT
                    .lock()
                    .unwrap_or_else(|error| error.into_inner()) = Placement::Down;
                let _ = resize_overlay(&event_window, false);
                #[cfg(target_os = "windows")]
                let _ = event_window.set_focusable(false);
                let _ = event_window.set_ignore_cursor_events(true);
                let _ = event_window
                    .eval("window.__jestyOverlayMode&&window.__jestyOverlayMode(false)");
            }
        }
        _ => {}
    });

    Ok(())
}

/// Resizes the interactive overlay for its player panels (queue, lyrics,
/// party), keeping the collapsed bar anchored to the screen edge it sits on.
pub fn resize(app: &AppHandle, width: f64, height: f64) -> &'static str {
    resize_window(app, width, height, &PANEL_PLACEMENT)
}

/// Resizes the overlay window around its collapsed bar, storing the chosen
/// panel direction in `placement_lock`.
fn resize_window(
    app: &AppHandle,
    width: f64,
    height: f64,
    placement_lock: &Mutex<Placement>,
) -> &'static str {
    let Some(window) = app.get_webview_window(OVERLAY_LABEL) else {
        return Placement::Down.as_str();
    };
    if !width.is_finite() || !height.is_finite() {
        return Placement::Down.as_str();
    }
    let width = width.clamp(PLAYER_MIN_WIDTH, PLAYER_MAX_WIDTH);
    let height = height.clamp(PLAYER_MIN_HEIGHT, PLAYER_MAX_HEIGHT);

    // Serialize resizes so two quick panel changes cannot disagree about the
    // direction the window is growing in.
    let _resize_guard = RESIZE_LOCK
        .lock()
        .unwrap_or_else(|error| error.into_inner());
    let preferred = *placement_lock
        .lock()
        .unwrap_or_else(|error| error.into_inner());

    let scale = window.scale_factor().unwrap_or(1.0).max(0.0);
    let scale = if scale > 0.0 { scale } else { 1.0 };
    let desired_width = logical_to_physical(width, scale);
    let desired_height = logical_to_physical(height, scale);
    let collapsed_height = logical_to_physical(INTERACTIVE_HEIGHT, scale);
    let current_position = window
        .outer_position()
        .unwrap_or_else(|_| PhysicalPosition::new(0, 0));
    let current_size = window
        .outer_size()
        .unwrap_or_else(|_| tauri::PhysicalSize::new(desired_width, desired_height));

    let monitor = current_monitor(&window);

    let result = match monitor {
        Some(monitor) => place_window(
            (current_position.x, current_position.y),
            (current_size.width, current_size.height),
            (desired_width, desired_height),
            dock_bounds(&monitor),
            preferred,
            collapsed_height,
        ),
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
    *placement_lock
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

fn current_dock() -> Dock {
    *DOCK.lock().unwrap_or_else(|error| error.into_inner())
}

fn dock_path(app: &AppHandle) -> Option<PathBuf> {
    app.path()
        .app_config_dir()
        .ok()
        .map(|directory| directory.join("overlay-anchor.json"))
}

fn load_dock(app: &AppHandle) -> Dock {
    let saved = dock_path(app)
        .and_then(|path| fs::read_to_string(path).ok())
        .and_then(|raw| serde_json::from_str::<SavedDock>(&raw).ok());
    let Some(saved) = saved else {
        return DEFAULT_DOCK;
    };
    let horizontal = saved
        .horizontal
        .map(Axis::from_i8)
        .unwrap_or(match saved.right {
            Some(true) => Axis::End,
            Some(false) => Axis::Start,
            None => DEFAULT_DOCK.horizontal,
        });
    let vertical = saved
        .vertical
        .map(Axis::from_i8)
        .unwrap_or(match saved.bottom {
            Some(true) => Axis::End,
            Some(false) => Axis::Start,
            None => DEFAULT_DOCK.vertical,
        });
    Dock {
        horizontal,
        vertical,
        x: saved.x.unwrap_or(0),
        y: saved.y.unwrap_or(0),
    }
}

fn save_dock(app: &AppHandle, dock: Dock) {
    let Some(path) = dock_path(app) else {
        return;
    };
    if let Some(parent) = path.parent() {
        let _ = fs::create_dir_all(parent);
    }
    let body = serde_json::json!({
        "horizontal": dock.horizontal.as_i8(),
        "vertical": dock.vertical.as_i8(),
        "x": dock.x,
        "y": dock.y,
    });
    let _ = fs::write(path, body.to_string());
}

/// Decides, per axis, whether a window rect sticks to an edge. A window that
/// touches or overflows an edge (negative gap) also snaps to it; a window far
/// from both edges keeps its own coordinate on that axis.
fn dock_axes(
    position: (i32, i32),
    size: (u32, u32),
    work: (i32, i32, u32, u32),
    threshold: i64,
) -> (Axis, Axis) {
    let left = work.0 as i64;
    let top = work.1 as i64;
    let right = left + work.2 as i64;
    let bottom = top + work.3 as i64;
    let x = position.0 as i64;
    let y = position.1 as i64;
    let w = size.0 as i64;
    let h = size.1 as i64;

    let left_gap = x - left;
    let right_gap = right - (x + w);
    let horizontal = if left_gap <= right_gap {
        if left_gap <= threshold {
            Axis::Start
        } else {
            Axis::Free
        }
    } else if right_gap <= threshold {
        Axis::End
    } else {
        Axis::Free
    };

    let top_gap = y - top;
    let bottom_gap = bottom - (y + h);
    let vertical = if top_gap <= bottom_gap {
        if top_gap <= threshold {
            Axis::Start
        } else {
            Axis::Free
        }
    } else if bottom_gap <= threshold {
        Axis::End
    } else {
        Axis::Free
    };

    (horizontal, vertical)
}

/// Reads the current window rect into a dock, snapping only the axes that are
/// near an edge (or pushed off-screen).
fn dock_from_window(window: &WebviewWindow) -> Dock {
    let fallback = current_dock();
    let Some(monitor) = current_monitor(window) else {
        return fallback;
    };
    let (Ok(position), Ok(size)) = (window.outer_position(), window.outer_size()) else {
        return fallback;
    };
    let bounds = dock_bounds(&monitor);
    let scale = window.scale_factor().unwrap_or(1.0).max(0.1);
    let threshold = (SNAP_THRESHOLD * scale).round() as i64;
    let (horizontal, vertical) = dock_axes(
        (position.x, position.y),
        (size.width, size.height),
        bounds,
        threshold,
    );
    Dock {
        horizontal,
        vertical,
        x: position.x,
        y: position.y,
    }
}

/// Where a window of `width_px`×`height_px` sits for a dock. Docked axes stay
/// flush to their edge; free axes keep their coordinate, clamped inside.
fn dock_position(
    work_position: (i32, i32),
    work_size: (u32, u32),
    scale: f64,
    dock: Dock,
    width_px: i32,
    height_px: i32,
    margin_logical: f64,
) -> (i32, i32) {
    let margin = (margin_logical * scale).round() as i32;
    let left = work_position.0;
    let top = work_position.1;
    let right = left + work_size.0 as i32;
    let bottom = top + work_size.1 as i32;
    let x = match dock.horizontal {
        Axis::Start => left + margin,
        Axis::End => right - width_px - margin,
        Axis::Free => dock.x,
    };
    let y = match dock.vertical {
        Axis::Start => top + margin,
        Axis::End => bottom - height_px - margin,
        Axis::Free => dock.y,
    };
    let max_x = (right - width_px).max(left);
    let max_y = (bottom - height_px).max(top);
    (x.clamp(left, max_x), y.clamp(top, max_y))
}

fn current_monitor(window: &WebviewWindow) -> Option<tauri::Monitor> {
    window
        .current_monitor()
        .ok()
        .flatten()
        .or_else(|| window.primary_monitor().ok().flatten())
}

/// Bounds the overlay may dock to. Windows uses the full monitor so the
/// always-on-top overlay can sit over the taskbar; macOS and Linux keep the
/// work area so the card avoids the menu bar, Dock and desktop panels.
fn dock_bounds(monitor: &tauri::Monitor) -> (i32, i32, u32, u32) {
    #[cfg(target_os = "windows")]
    {
        let position = monitor.position();
        let size = monitor.size();
        (position.x, position.y, size.width, size.height)
    }
    #[cfg(not(target_os = "windows"))]
    {
        let work = monitor.work_area();
        (
            work.position.x,
            work.position.y,
            work.size.width,
            work.size.height,
        )
    }
}

fn place_docked(window: &WebviewWindow, width: f64, height: f64, dock: Dock) {
    let Some(monitor) = current_monitor(window) else {
        return;
    };
    let bounds = dock_bounds(&monitor);
    let scale = window.scale_factor().unwrap_or(1.0).max(0.1);
    let width_px = (width * scale).round() as i32;
    let height_px = (height * scale).round() as i32;
    let (x, y) = dock_position(
        (bounds.0, bounds.1),
        (bounds.2, bounds.3),
        scale,
        dock,
        width_px,
        height_px,
        EDGE_MARGIN,
    );
    let _ = window.set_position(PhysicalPosition::new(x, y));
}

/// Resizes the HUD around its docked edges: expanding from the passive card
/// grows inward from whichever edges are docked, while free axes stay put.
fn resize_overlay(window: &WebviewWindow, interactive: bool) -> Result<(), String> {
    let (width, height) = if interactive {
        (INTERACTIVE_WIDTH, INTERACTIVE_HEIGHT)
    } else {
        (PASSIVE_WIDTH, PASSIVE_HEIGHT)
    };
    let scale = window.scale_factor().unwrap_or(1.0).max(0.1);
    let new_w = (width * scale).round() as i32;
    let new_h = (height * scale).round() as i32;
    let dock = if interactive {
        current_dock()
    } else {
        let dock = dock_from_window(window);
        *DOCK.lock().unwrap_or_else(|error| error.into_inner()) = dock;
        save_dock(window.app_handle(), dock);
        dock
    };
    if let Some(monitor) = current_monitor(window) {
        let bounds = dock_bounds(&monitor);
        let (x, y) = dock_position(
            (bounds.0, bounds.1),
            (bounds.2, bounds.3),
            scale,
            dock,
            new_w,
            new_h,
            EDGE_MARGIN,
        );
        let _ = window.set_position(PhysicalPosition::new(x, y));
    }
    window
        .set_size(LogicalSize::new(width, height))
        .map_err(|error| error.to_string())?;
    Ok(())
}

/// Watches for clicks outside the interactive overlay on Windows. The window is
/// non-activating there (`WS_EX_NOACTIVATE`), so it never receives a focus-loss
/// event like macOS/Linux; this restores the same behaviour: a click elsewhere
/// returns the overlay to its passive card (and snaps it to the nearest edges).
#[cfg(target_os = "windows")]
mod windows_watcher {
    use super::*;
    use std::time::Duration;
    use windows::Win32::Foundation::POINT;
    use windows::Win32::UI::Input::KeyboardAndMouse::{GetAsyncKeyState, VK_LBUTTON};
    use windows::Win32::UI::WindowsAndMessaging::GetCursorPos;

    static STARTED: OnceLock<()> = OnceLock::new();

    pub fn start(app: &AppHandle) {
        if STARTED.set(()).is_err() {
            return;
        }
        let app = app.clone();
        std::thread::spawn(move || {
            let mut was_interactive = false;
            let mut was_down = false;
            loop {
                std::thread::sleep(Duration::from_millis(25));
                let interactive = INTERACTIVE.load(Ordering::SeqCst);
                if !interactive {
                    was_interactive = false;
                    was_down = false;
                    continue;
                }
                let down = unsafe { (GetAsyncKeyState(VK_LBUTTON.0 as i32) as u16 & 0x8000) != 0 };
                if !was_interactive {
                    // The hotkey can be pressed while a mouse button is already
                    // held (for example in a game); only clicks that start
                    // after the overlay became interactive should close it.
                    was_interactive = true;
                    was_down = down;
                    continue;
                }
                if down && !was_down {
                    let outside = unsafe {
                        let mut point = POINT::default();
                        if GetCursorPos(&mut point).is_err() {
                            false
                        } else {
                            app.get_webview_window(OVERLAY_LABEL)
                                .map(|window| {
                                    match (window.outer_position(), window.outer_size()) {
                                        (Ok(position), Ok(size)) => {
                                            point.x < position.x
                                                || point.y < position.y
                                                || point.x >= position.x + size.width as i32
                                                || point.y >= position.y + size.height as i32
                                        }
                                        _ => false,
                                    }
                                })
                                .unwrap_or(false)
                        }
                    };
                    if outside {
                        let handle = app.clone();
                        let _ = app.run_on_main_thread(move || {
                            let _ = set_interactive(&handle, false);
                        });
                    }
                }
                was_down = down;
            }
        });
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    const WORK: (i32, i32, u32, u32) = (0, 0, 1920, 1080);

    fn dock(h: Axis, v: Axis, x: i32, y: i32) -> Dock {
        Dock {
            horizontal: h,
            vertical: v,
            x,
            y,
        }
    }

    #[test]
    fn touching_the_bottom_only_sticks_to_the_bottom_edge() {
        // 5 cm from either side, sitting on the bottom edge.
        let (h, v) = dock_axes((600, 1080 - 116), (380, 116), WORK, 48);
        assert_eq!((h, v), (Axis::Free, Axis::End));

        let passive = dock_position(
            (0, 0),
            (1920, 1080),
            1.0,
            dock(Axis::Free, Axis::End, 600, 1080 - 116),
            196,
            64,
            0.0,
        );
        assert_eq!(passive, (600, 1080 - 64));
    }

    #[test]
    fn touching_both_edges_docks_into_the_corner() {
        let (h, v) = dock_axes((1920 - 380, 1080 - 116), (380, 116), WORK, 48);
        assert_eq!((h, v), (Axis::End, Axis::End));

        let (h, v) = dock_axes((4, 4), (380, 116), WORK, 48);
        assert_eq!((h, v), (Axis::Start, Axis::Start));
    }

    #[test]
    fn dragging_off_screen_pulls_back_to_the_edge_and_corner() {
        // Pushed past the right and bottom edges.
        let (h, v) = dock_axes((1900, 1100), (380, 116), WORK, 48);
        assert_eq!((h, v), (Axis::End, Axis::End));

        // Pushed past the left edge only, vertically in the middle.
        let (h, v) = dock_axes((-40, 500), (380, 116), WORK, 48);
        assert_eq!((h, v), (Axis::Start, Axis::Free));
    }

    #[test]
    fn a_window_in_the_middle_stays_free_on_both_axes() {
        let (h, v) = dock_axes((600, 400), (380, 116), WORK, 48);
        assert_eq!((h, v), (Axis::Free, Axis::Free));
    }

    #[test]
    fn expanding_from_a_free_bottom_position_grows_up_in_place() {
        let d = dock(Axis::Free, Axis::End, 600, 1080 - 64);
        let (x, y) = dock_position((0, 0), (1920, 1080), 1.0, d, 380, 116, 0.0);
        assert_eq!(x, 600);
        assert_eq!(y, 1080 - 116);
    }

    #[test]
    fn docked_corners_sit_flush_with_the_screen() {
        assert_eq!(
            dock_position(
                (0, 0),
                (1920, 1080),
                1.0,
                dock(Axis::End, Axis::Start, 0, 0),
                196,
                64,
                0.0
            ),
            (1920 - 196, 0)
        );
        assert_eq!(
            dock_position(
                (0, 0),
                (1920, 1080),
                1.0,
                dock(Axis::Start, Axis::End, 0, 0),
                196,
                64,
                0.0
            ),
            (0, 1080 - 64)
        );
    }

    #[test]
    fn clamps_free_positions_inside_the_work_area() {
        let (x, y) = dock_position(
            (100, 100),
            (400, 300),
            1.0,
            dock(Axis::Free, Axis::Free, 9999, -9999),
            196,
            64,
            0.0,
        );
        assert_eq!((x, y), (500 - 196, 100));
    }

    #[test]
    fn scales_the_snap_margin_with_the_display() {
        let (x, y) = dock_position(
            (0, 0),
            (3840, 2160),
            2.0,
            dock(Axis::End, Axis::End, 0, 0),
            392,
            128,
            10.0,
        );
        assert_eq!(x, 3840 - 392 - 20);
        assert_eq!(y, 2160 - 128 - 20);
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
