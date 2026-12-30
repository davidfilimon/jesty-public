//! Tells the webview when the desktop suspends and wakes up.
//!
//! Closing a laptop lid (or locking the display) suspends the machine while the
//! player may still be loaded. WebKit/WebView and the OS media stack can then
//! resume the last `<audio>` element on wake, which looks like Jesty starting
//! playback by itself. The UI pauses before the sleep and keeps the track paused
//! after the wake; this module only delivers the two moments.

#[cfg(target_os = "macos")]
mod imp {
    use std::ffi::CStr;
    use std::sync::atomic::{AtomicU64, Ordering};
    use std::time::{SystemTime, UNIX_EPOCH};

    use block::ConcreteBlock;
    use objc::runtime::Object;
    use objc::{class, msg_send, sel, sel_impl};
    use tauri::{AppHandle, Manager};

    type Id = *mut Object;
    static SLEEP_AT_MS: AtomicU64 = AtomicU64::new(0);

    fn now_ms() -> u64 {
        SystemTime::now()
            .duration_since(UNIX_EPOCH)
            .map(|duration| duration.as_millis() as u64)
            .unwrap_or(0)
    }

    unsafe fn ns_string(value: &CStr) -> Id {
        msg_send![class!(NSString), stringWithUTF8String: value.as_ptr()]
    }

    fn notify(app: &AppHandle, action: &'static str, sleep_at_ms: Option<u64>) {
        let call = match sleep_at_ms {
            Some(at) => {
                format!("window.__jestySystemEvent&&window.__jestySystemEvent('{action}', {at})")
            }
            None => format!("window.__jestySystemEvent&&window.__jestySystemEvent('{action}')"),
        };
        let handle = app.clone();
        let _ = app.run_on_main_thread(move || {
            if let Some(window) = handle.get_webview_window("main") {
                let _ = window.eval(&call);
            }
        });
    }

    unsafe fn attach(center: Id, app: AppHandle, name: &CStr, action: &'static str) {
        let handler = ConcreteBlock::new(move |_note: Id| match action {
            "sleep" => {
                SLEEP_AT_MS.store(now_ms(), Ordering::SeqCst);
                crate::media::mark_paused(&app);
                notify(&app, action, None);
            }
            "wake" => {
                let sleep_at = SLEEP_AT_MS.swap(0, Ordering::SeqCst);
                crate::media::mark_paused(&app);
                notify(&app, action, (sleep_at > 0).then_some(sleep_at));
            }
            _ => notify(&app, action, None),
        })
        .copy();

        let nil: Id = std::ptr::null_mut();
        // The notification center keeps the observer alive; the token is only
        // needed to remove it, which this process never does.
        let _token: Id = msg_send![
            center,
            addObserverForName: ns_string(name)
            object: nil
            queue: nil
            usingBlock: &*handler
        ];

        // One window and one registration for the process lifetime, so the
        // block can stay for as long as the app runs.
        std::mem::forget(handler);
    }

    pub fn init(app: &AppHandle) {
        unsafe {
            let workspace: Id = msg_send![class!(NSWorkspace), sharedWorkspace];
            if workspace.is_null() {
                return;
            }
            let center: Id = msg_send![workspace, notificationCenter];
            if center.is_null() {
                return;
            }

            // The system-wide sleep covers a closed laptop lid; the wake pair
            // lets the UI keep the track paused after WebKit tries to resume it.
            // Some Macs only report the display sleep/wake, so that event arms
            // the UI's late-resume guard when the player was already paused.
            attach(
                center,
                app.clone(),
                c"NSWorkspaceWillSleepNotification",
                "sleep",
            );
            attach(
                center,
                app.clone(),
                c"NSWorkspaceDidWakeNotification",
                "wake",
            );
            attach(
                center,
                app.clone(),
                c"NSWorkspaceScreensDidSleepNotification",
                "screenSleep",
            );
            attach(
                center,
                app.clone(),
                c"NSWorkspaceScreensDidWakeNotification",
                "screenWake",
            );
        }
    }
}

#[cfg(target_os = "windows")]
mod imp {
    use std::sync::OnceLock;

    use tauri::{AppHandle, Manager};
    use windows::Win32::Foundation::{HWND, LPARAM, LRESULT, WPARAM};
    use windows::Win32::UI::Shell::{DefSubclassProc, SetWindowSubclass};
    use windows::Win32::UI::WindowsAndMessaging::{
        PBT_APMRESUMEAUTOMATIC, PBT_APMRESUMESUSPEND, PBT_APMSUSPEND, WM_POWERBROADCAST,
    };

    const SUBCLASS_ID: usize = 0x4A45_5057; // "JEPW"

    static APP: OnceLock<AppHandle> = OnceLock::new();

    pub fn init(app: &AppHandle) {
        let Some(window) = app.get_webview_window("main") else {
            return;
        };
        let Ok(hwnd) = window.hwnd() else {
            return;
        };
        let _ = APP.set(app.clone());

        // `setup` runs on the thread that owns the window, which is where the
        // subclass must be installed.
        unsafe {
            let _ = SetWindowSubclass(hwnd, Some(subclass_proc), SUBCLASS_ID, 0);
        }
    }

    fn notify(action: &'static str) {
        if let Some(app) = APP.get() {
            if let Some(window) = app.get_webview_window("main") {
                let _ = window.eval(&format!(
                    "window.__jestySystemEvent&&window.__jestySystemEvent('{action}')"
                ));
            }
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
        // Suspend covers a closed laptop lid; a mere screen lock keeps the
        // machine awake, so playback keeps going there.
        if msg == WM_POWERBROADCAST {
            match wparam.0 as u32 {
                PBT_APMSUSPEND => notify("sleep"),
                PBT_APMRESUMEAUTOMATIC | PBT_APMRESUMESUSPEND => notify("wake"),
                _ => {}
            }
        }

        DefSubclassProc(hwnd, msg, wparam, lparam)
    }
}

#[cfg(target_os = "linux")]
mod imp {
    use tauri::{AppHandle, Manager};

    pub fn init(app: &AppHandle) {
        let Ok(connection) = gio::bus_get_sync(gio::BusType::System, None::<&gio::Cancellable>)
        else {
            // No system bus (a container, or a minimal distro) is not fatal:
            // playback simply keeps its normal behaviour there.
            return;
        };

        let handle = app.clone();
        let subscription = connection.subscribe_to_signal(
            Some("org.freedesktop.login1"),
            Some("org.freedesktop.login1.Manager"),
            Some("PrepareForSleep"),
            Some("/org/freedesktop/login1"),
            None,
            gio::DBusSignalFlags::NONE,
            move |signal| {
                let sleeping = signal
                    .parameters
                    .get::<(bool,)>()
                    .map(|(value,)| value)
                    .unwrap_or(false);
                if let Some(window) = handle.get_webview_window("main") {
                    let action = if sleeping { "sleep" } else { "wake" };
                    let _ = window.eval(&format!(
                        "window.__jestySystemEvent&&window.__jestySystemEvent('{action}')"
                    ));
                }
            },
        );

        // The subscription unsubscribes when dropped; keep it for the app's life.
        std::mem::forget(subscription);
    }
}

#[cfg(not(any(target_os = "macos", target_os = "windows", target_os = "linux")))]
mod imp {
    use tauri::AppHandle;

    pub fn init(_app: &AppHandle) {}
}

pub use imp::init;
