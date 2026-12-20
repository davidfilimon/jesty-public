//! Adds the Windows taskbar thumbnail toolbar: skip backwards, a play/pause
//! toggle and skip forwards, shown when the pointer hovers the app's taskbar
//! button.
//!
//! The buttons are native `THUMBBUTTON`s on the window's taskbar thumbnail. A
//! click arrives as `WM_COMMAND`/`THBN_CLICKED`; the window is subclassed to
//! catch it and the action is forwarded to the webview through the same
//! `window.__jestyMediaEvent` bridge the macOS media commands use. The webview
//! reports playback state through `/__media/state`, so the toggle shows play
//! while paused and previous/next disable when there is no track to move to.

#[cfg(target_os = "windows")]
mod imp {
    use std::os::windows::ffi::OsStrExt;
    use std::sync::atomic::{AtomicBool, AtomicUsize, Ordering};
    use std::sync::{Mutex, OnceLock};

    use tauri::{AppHandle, Manager};
    use windows::core::{IUnknown, PCWSTR};
    use windows::Win32::Foundation::{HWND, LPARAM, LRESULT, WPARAM};
    use windows::Win32::System::Com::{
        CoCreateInstance, CoInitializeEx, CLSCTX_INPROC_SERVER, COINIT_APARTMENTTHREADED,
    };
    use windows::Win32::UI::Shell::{
        DefSubclassProc, ITaskbarList3, SetWindowSubclass, TaskbarList, THBF_DISABLED,
        THBF_ENABLED, THBN_CLICKED, THB_FLAGS, THB_ICON, THB_TOOLTIP, THUMBBUTTON,
        THUMBBUTTONFLAGS,
    };
    use windows::Win32::UI::WindowsAndMessaging::{
        GetSystemMetrics, LoadImageW, SetWindowTextW, HICON, IMAGE_ICON, LR_LOADFROMFILE,
        SM_CXSMICON, SM_CYSMICON, WM_COMMAND,
    };

    const BUTTON_PREVIOUS: u32 = 1;
    const BUTTON_PLAY_PAUSE: u32 = 2;
    const BUTTON_NEXT: u32 = 3;
    const SUBCLASS_ID: usize = 0x4A45_5354; // "JEST"

    static APP: OnceLock<AppHandle> = OnceLock::new();
    /// Raw HWND/HICON pointers, used only on the main thread.
    static WINDOW: AtomicUsize = AtomicUsize::new(0);
    static PREVIOUS_ICON: AtomicUsize = AtomicUsize::new(0);
    static PAUSE_ICON: AtomicUsize = AtomicUsize::new(0);
    static PLAY_ICON: AtomicUsize = AtomicUsize::new(0);
    static NEXT_ICON: AtomicUsize = AtomicUsize::new(0);
    static PLAYING: AtomicBool = AtomicBool::new(false);
    static CAN_PREVIOUS: AtomicBool = AtomicBool::new(true);
    static CAN_NEXT: AtomicBool = AtomicBool::new(true);
    /// Shown as the window title/taskbar thumbnail tooltip while a song plays.
    static TITLE: Mutex<String> = Mutex::new(String::new());

    const PREVIOUS_BYTES: &[u8] = include_bytes!("../icons/taskbar-previous.ico");
    const PAUSE_BYTES: &[u8] = include_bytes!("../icons/taskbar-pause.ico");
    const PLAY_BYTES: &[u8] = include_bytes!("../icons/taskbar-play.ico");
    const NEXT_BYTES: &[u8] = include_bytes!("../icons/taskbar-next.ico");

    /// Installs the thumbnail toolbar once the main window exists. The shell
    /// object lives on the thread that owns the window, so everything happens
    /// on the main thread.
    pub fn init(app: &AppHandle) {
        let Some(window) = app.get_webview_window("main") else {
            return;
        };
        let Ok(hwnd) = window.hwnd() else {
            return;
        };
        let _ = APP.set(app.clone());
        WINDOW.store(hwnd.0 as usize, Ordering::Relaxed);

        let handle = app.clone();
        let _ = handle.run_on_main_thread(move || unsafe {
            // WebView2 already initialized COM on the main thread; a repeated
            // call returns S_FALSE or RPC_E_CHANGED_MODE and is harmless.
            let _ = CoInitializeEx(None, COINIT_APARTMENTTHREADED);

            // `HWND` is not `Send`, so the closure cannot capture it; the atomic
            // already holds the window for the thread that owns it.
            let raw_window = WINDOW.load(Ordering::Relaxed);
            if raw_window == 0 {
                return;
            }
            let hwnd = HWND(raw_window as *mut core::ffi::c_void);

            let width = GetSystemMetrics(SM_CXSMICON);
            let height = GetSystemMetrics(SM_CYSMICON);
            let Some(previous) = load_icon(PREVIOUS_BYTES, "previous", width, height) else {
                return;
            };
            let Some(pause) = load_icon(PAUSE_BYTES, "pause", width, height) else {
                return;
            };
            let Some(play) = load_icon(PLAY_BYTES, "play", width, height) else {
                return;
            };
            let Some(next) = load_icon(NEXT_BYTES, "next", width, height) else {
                return;
            };

            PREVIOUS_ICON.store(previous.0 as usize, Ordering::Relaxed);
            PAUSE_ICON.store(pause.0 as usize, Ordering::Relaxed);
            PLAY_ICON.store(play.0 as usize, Ordering::Relaxed);
            NEXT_ICON.store(next.0 as usize, Ordering::Relaxed);

            let buttons = [
                button(BUTTON_PREVIOUS, previous, "Previous", THBF_ENABLED),
                button(BUTTON_PLAY_PAUSE, pause, "Play or pause", THBF_ENABLED),
                button(BUTTON_NEXT, next, "Next", THBF_ENABLED),
            ];

            let created: windows::core::Result<ITaskbarList3> =
                CoCreateInstance(&TaskbarList, None::<&IUnknown>, CLSCTX_INPROC_SERVER);
            if let Ok(taskbar) = created {
                let _ = taskbar.HrInit();
                let _ = taskbar.ThumbBarAddButtons(hwnd, &buttons);
            }

            // Paint the idle state now (play + previous enabled); the webview
            // syncs the real state as soon as the player reports it.
            update_buttons();

            let _ = SetWindowSubclass(hwnd, Some(subclass_proc), SUBCLASS_ID, 0);
        });
    }

    /// Mirrors the player's play/pause and previous availability on the
    /// thumbnail toolbar. Called from the loopback server thread, so the actual
    /// update hops to the thread that owns the window.
    pub fn sync_state(app: &AppHandle, payload: &serde_json::Value) {
        let playing = payload.get("playing").and_then(|value| value.as_bool());
        let can_previous = payload.get("canPrevious").and_then(|value| value.as_bool());
        let can_next = payload.get("canNext").and_then(|value| value.as_bool());
        let title = payload.get("title").and_then(|value| value.as_str());
        let artist = payload.get("artist").and_then(|value| value.as_str());
        let has_title = title.is_some() || artist.is_some();
        if playing.is_none() && can_previous.is_none() && can_next.is_none() && !has_title {
            return;
        }
        if let Some(value) = playing {
            PLAYING.store(value, Ordering::Relaxed);
        }
        if let Some(value) = can_previous {
            CAN_PREVIOUS.store(value, Ordering::Relaxed);
        }
        if let Some(value) = can_next {
            CAN_NEXT.store(value, Ordering::Relaxed);
        }
        if has_title {
            let label = window_title(title.unwrap_or(""), artist.unwrap_or(""));
            if let Ok(mut guard) = TITLE.lock() {
                *guard = label;
            }
        }

        let handle = app.clone();
        let _ = handle.run_on_main_thread(|| unsafe {
            update_buttons();
            update_title();
        });
    }

    /// The hover preview in the Windows taskbar shows this label above the
    /// thumbnail toolbar buttons, so it doubles as the now-playing caption.
    fn window_title(title: &str, artist: &str) -> String {
        let title = title.trim();
        let artist = artist.trim();
        let label = match (title.is_empty(), artist.is_empty()) {
            (true, true) => "Jesty".to_string(),
            (false, true) => title.to_string(),
            (true, false) => artist.to_string(),
            (false, false) => format!("{title} — {artist}"),
        };
        if label.chars().count() > 120 {
            let mut shortened: String = label.chars().take(119).collect();
            shortened.push('…');
            shortened
        } else {
            label
        }
    }

    unsafe fn update_title() {
        let window = WINDOW.load(Ordering::Relaxed);
        if window == 0 {
            return;
        }
        let label = TITLE
            .lock()
            .map(|guard| guard.clone())
            .unwrap_or_else(|_| "Jesty".to_string());
        let wide: Vec<u16> = label.encode_utf16().chain(std::iter::once(0)).collect();
        let hwnd = HWND(window as *mut core::ffi::c_void);
        let _ = SetWindowTextW(hwnd, PCWSTR(wide.as_ptr()));

        let created: windows::core::Result<ITaskbarList3> =
            CoCreateInstance(&TaskbarList, None::<&IUnknown>, CLSCTX_INPROC_SERVER);
        if let Ok(taskbar) = created {
            let _ = taskbar.HrInit();
            let _ = taskbar.SetThumbnailTooltip(hwnd, PCWSTR(wide.as_ptr()));
        }
    }

    unsafe fn update_buttons() {
        let window = WINDOW.load(Ordering::Relaxed);
        let previous_icon = PREVIOUS_ICON.load(Ordering::Relaxed);
        let pause_icon = PAUSE_ICON.load(Ordering::Relaxed);
        let play_icon = PLAY_ICON.load(Ordering::Relaxed);
        let next_icon = NEXT_ICON.load(Ordering::Relaxed);
        if window == 0 || previous_icon == 0 || pause_icon == 0 || play_icon == 0 || next_icon == 0
        {
            return;
        }

        let playing = PLAYING.load(Ordering::Relaxed);
        let can_previous = CAN_PREVIOUS.load(Ordering::Relaxed);
        let can_next = CAN_NEXT.load(Ordering::Relaxed);
        let hwnd = HWND(window as *mut core::ffi::c_void);
        let icon_pointer = if playing { pause_icon } else { play_icon };
        let icon = HICON(icon_pointer as *mut core::ffi::c_void);
        let previous = HICON(previous_icon as *mut core::ffi::c_void);
        let next = HICON(next_icon as *mut core::ffi::c_void);
        let previous_flags = if can_previous {
            THBF_ENABLED
        } else {
            THBF_DISABLED
        };
        let next_flags = if can_next {
            THBF_ENABLED
        } else {
            THBF_DISABLED
        };

        let buttons = [
            button(BUTTON_PREVIOUS, previous, "Previous", previous_flags),
            button(
                BUTTON_PLAY_PAUSE,
                icon,
                if playing { "Pause" } else { "Play" },
                THBF_ENABLED,
            ),
            button(BUTTON_NEXT, next, "Next", next_flags),
        ];

        let created: windows::core::Result<ITaskbarList3> =
            CoCreateInstance(&TaskbarList, None::<&IUnknown>, CLSCTX_INPROC_SERVER);
        if let Ok(taskbar) = created {
            let _ = taskbar.HrInit();
            let _ = taskbar.ThumbBarUpdateButtons(hwnd, &buttons);
        }
    }

    unsafe extern "system" fn subclass_proc(
        hwnd: HWND,
        msg: u32,
        wparam: WPARAM,
        lparam: LPARAM,
        _id: usize,
        _data: usize,
    ) -> LRESULT {
        if msg == WM_COMMAND {
            let id = (wparam.0 & 0xFFFF) as u32;
            let code = ((wparam.0 >> 16) & 0xFFFF) as u32;
            if code == THBN_CLICKED {
                if let Some(app) = APP.get() {
                    let script = match id {
                        BUTTON_PREVIOUS => {
                            "window.__jestyMediaEvent&&window.__jestyMediaEvent('previous')"
                        }
                        BUTTON_PLAY_PAUSE => {
                            "window.__jestyMediaEvent&&window.__jestyMediaEvent('toggle')"
                        }
                        BUTTON_NEXT => "window.__jestyMediaEvent&&window.__jestyMediaEvent('next')",
                        _ => "",
                    };
                    if !script.is_empty() {
                        if let Some(window) = app.get_webview_window("main") {
                            let _ = window.eval(script);
                        }
                    }
                }
                return LRESULT(0);
            }
        }

        DefSubclassProc(hwnd, msg, wparam, lparam)
    }

    fn button(id: u32, icon: HICON, tip: &str, flags: THUMBBUTTONFLAGS) -> THUMBBUTTON {
        let mut sz_tip = [0u16; 260];
        for (slot, unit) in sz_tip.iter_mut().zip(tip.encode_utf16()) {
            *slot = unit;
        }
        THUMBBUTTON {
            dwMask: THB_ICON | THB_TOOLTIP | THB_FLAGS,
            iId: id,
            iBitmap: 0,
            hIcon: icon,
            szTip: sz_tip,
            dwFlags: flags,
        }
    }

    /// `LoadImageW` reads `.ico` files from disk, so the embedded copies are
    /// written to the temp directory once per launch.
    unsafe fn load_icon(bytes: &[u8], name: &str, width: i32, height: i32) -> Option<HICON> {
        let path = std::env::temp_dir().join(format!("jesty-taskbar-{name}.ico"));
        if std::fs::write(&path, bytes).is_err() {
            return None;
        }

        let mut wide: Vec<u16> = path.as_os_str().encode_wide().collect();
        wide.push(0);
        let handle = LoadImageW(
            None,
            PCWSTR(wide.as_ptr()),
            IMAGE_ICON,
            width,
            height,
            LR_LOADFROMFILE,
        )
        .ok()?;
        if handle.is_invalid() {
            return None;
        }
        Some(HICON(handle.0))
    }
}

#[cfg(not(target_os = "windows"))]
mod imp {
    use tauri::AppHandle;

    pub fn init(_app: &AppHandle) {}

    pub fn sync_state(_app: &AppHandle, _payload: &serde_json::Value) {}
}

pub use imp::{init, sync_state};
