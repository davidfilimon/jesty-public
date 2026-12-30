//! Adds and keeps alive the OS media commands on macOS (`MPRemoteCommandCenter`).
//!
//! WKWebView's Media Session publishes title, artist, artwork and position, but
//! it cannot expose `like` or `shuffle`, and its `RemoteCommandListenerMac` can
//! overwrite `MPRemoteCommandCenter` when `<audio>` starts playing. We enable the
//! full transport set in the host, attach handlers only for the commands WebKit
//! cannot provide (previous/next, seek, like, shuffle), keep their
//! enabled/active/shuffle flags in sync with the UI, and re-assert them briefly
//! after playback starts so notch apps and Control Center keep every button
//! visible. Play/pause/toggle stay WebKit's, so one click cannot toggle twice.

// The `block` crate's macro emits `cfg(cargo-clippy)` probes that current rustc
// flags in this crate; they are harmless.
#![allow(unexpected_cfgs)]

#[cfg(target_os = "macos")]
mod imp {
    use std::ffi::CStr;
    use std::sync::atomic::{AtomicU64, Ordering};
    use std::sync::Mutex;
    use std::thread;
    use std::time::Duration;

    use block::ConcreteBlock;
    use objc::runtime::{Object, BOOL, NO, YES};
    use objc::{class, msg_send, sel, sel_impl};
    use tauri::{AppHandle, Manager};

    // Forces MediaPlayer.framework to load so `MPRemoteCommandCenter` exists.
    #[link(name = "MediaPlayer", kind = "framework")]
    extern "C" {}

    type Id = *mut Object;

    const SUCCESS: isize = 0;
    const SHUFFLE_OFF: isize = 0;
    const SHUFFLE_ITEMS: isize = 1;

    #[derive(Clone, Copy)]
    struct MediaState {
        can_previous: bool,
        can_next: bool,
        can_seek: bool,
        can_like: bool,
        liked: bool,
        can_shuffle: bool,
        shuffle: bool,
        playing: bool,
        position: Option<f64>,
        duration: Option<f64>,
    }

    impl Default for MediaState {
        fn default() -> Self {
            Self {
                can_previous: true,
                can_next: true,
                can_seek: true,
                can_like: true,
                liked: false,
                can_shuffle: true,
                shuffle: false,
                playing: false,
                position: None,
                duration: None,
            }
        }
    }

    static STATE: Mutex<MediaState> = Mutex::new(MediaState {
        can_previous: true,
        can_next: true,
        can_seek: true,
        can_like: true,
        liked: false,
        can_shuffle: true,
        shuffle: false,
        playing: false,
        position: None,
        duration: None,
    });
    static REASSERT_GEN: AtomicU64 = AtomicU64::new(0);

    pub fn init(app: &AppHandle) {
        let handle = app.clone();
        let _ = app.run_on_main_thread(move || unsafe {
            let center: Id = msg_send![class!(MPRemoteCommandCenter), sharedCommandCenter];

            let next: Id = msg_send![center, nextTrackCommand];
            let previous: Id = msg_send![center, previousTrackCommand];
            let seek: Id = msg_send![center, changePlaybackPositionCommand];
            let like: Id = msg_send![center, likeCommand];
            let shuffle: Id = msg_send![center, changeShuffleModeCommand];

            // Play/pause/toggle stay enabled below, but the host deliberately does
            // not attach handlers for them: WKWebView already owns those commands
            // and a second target would toggle twice on a single notch click.
            attach_simple(next, handle.clone(), "next");
            attach_simple(previous, handle.clone(), "previous");
            attach_seek(seek, handle.clone());
            attach_like(like, handle.clone());
            attach_shuffle(shuffle, handle.clone());

            let like_title = ns_string(c"Like");
            let _: () = msg_send![like, setLocalizedTitle: like_title];

            let state = STATE.lock().map(|guard| *guard).unwrap_or_default();
            apply_state_on_main_thread(state, false);
        });
    }

    /// Called by the desktop power watcher on system sleep/wake so the OS media
    /// UI immediately shows the paused transport state, even when the webview is
    /// frozen before it can deliver its own paused state frame.
    pub fn mark_paused(app: &AppHandle) {
        if let Ok(mut guard) = STATE.lock() {
            guard.playing = false;
        }
        let _ = app.run_on_main_thread(|| unsafe {
            let info: Id = msg_send![class!(MPNowPlayingInfoCenter), defaultCenter];
            let _: () = msg_send![info, setPlaybackState: 2usize]; // MPNowPlayingPlaybackStatePaused
            let current: Id = msg_send![info, nowPlayingInfo];
            if !current.is_null() {
                let mutable: Id = msg_send![current, mutableCopy];
                if !mutable.is_null() {
                    let zero: Id = msg_send![class!(NSNumber), numberWithDouble: 0.0];
                    let _: () = msg_send![
                        mutable,
                        setObject: zero
                        forKey: ns_string(c"MPNowPlayingInfoPropertyPlaybackRate")
                    ];
                    let _: () = msg_send![info, setNowPlayingInfo: mutable];
                    let _: () = msg_send![mutable, release];
                }
            }
        });
    }

    pub fn sync_state(app: &AppHandle, payload: &serde_json::Value) {
        let next_state = {
            let mut guard = match STATE.lock() {
                Ok(guard) => guard,
                Err(_) => return,
            };
            if let Some(value) = payload.get("canPrevious").and_then(|v| v.as_bool()) {
                guard.can_previous = value;
            }
            if let Some(value) = payload.get("canNext").and_then(|v| v.as_bool()) {
                guard.can_next = value;
            }
            if let Some(value) = payload.get("canSeek").and_then(|v| v.as_bool()) {
                guard.can_seek = value;
            }
            if let Some(value) = payload.get("canLike").and_then(|v| v.as_bool()) {
                guard.can_like = value;
            }
            if let Some(value) = payload.get("liked").and_then(|v| v.as_bool()) {
                guard.liked = value;
            }
            if let Some(value) = payload.get("canShuffle").and_then(|v| v.as_bool()) {
                guard.can_shuffle = value;
            }
            if let Some(value) = payload.get("shuffle").and_then(|v| v.as_bool()) {
                guard.shuffle = value;
            }
            if let Some(value) = payload.get("playing").and_then(|v| v.as_bool()) {
                guard.playing = value;
            }
            if let Some(value) = payload.get("position").and_then(|v| v.as_f64()) {
                guard.position = value.is_finite().then_some(value.max(0.0));
            }
            if let Some(value) = payload.get("duration").and_then(|v| v.as_f64()) {
                guard.duration = value.is_finite().then_some(value.max(0.0));
            }
            *guard
        };

        let reassert = payload
            .get("reassert")
            .and_then(|v| v.as_bool())
            .unwrap_or(false);

        let _ = app.run_on_main_thread(move || unsafe {
            apply_state_on_main_thread(next_state, false);
        });

        if reassert {
            let gen = REASSERT_GEN.fetch_add(1, Ordering::SeqCst) + 1;
            let handle = app.clone();
            thread::spawn(move || {
                for delay_ms in [250_u64, 700_u64] {
                    thread::sleep(Duration::from_millis(delay_ms));
                    if REASSERT_GEN.load(Ordering::SeqCst) != gen {
                        return;
                    }
                    let state = STATE.lock().map(|guard| *guard).unwrap_or_default();
                    let _ = handle.run_on_main_thread(move || unsafe {
                        apply_state_on_main_thread(state, true);
                    });
                }
            });
        }
    }

    unsafe fn apply_state_on_main_thread(state: MediaState, nudge: bool) {
        let center: Id = msg_send![class!(MPRemoteCommandCenter), sharedCommandCenter];

        let play: Id = msg_send![center, playCommand];
        let pause: Id = msg_send![center, pauseCommand];
        let toggle: Id = msg_send![center, togglePlayPauseCommand];
        let next: Id = msg_send![center, nextTrackCommand];
        let previous: Id = msg_send![center, previousTrackCommand];
        let seek: Id = msg_send![center, changePlaybackPositionCommand];
        let like: Id = msg_send![center, likeCommand];
        let shuffle: Id = msg_send![center, changeShuffleModeCommand];

        // MediaPlayer only republishes its supported commands to mediaremoted
        // when a property changes. When re-asserting after WKWebView's own
        // RemoteCommandListenerMac ran, briefly flip nextTrackCommand so the
        // full command center list (including like & shuffle) is pushed again.
        if nudge && state.can_next {
            let _: () = msg_send![next, setEnabled: NO];
        }

        let _: () = msg_send![play, setEnabled: YES];
        let _: () = msg_send![pause, setEnabled: YES];
        let _: () = msg_send![toggle, setEnabled: YES];
        let _: () = msg_send![previous, setEnabled: to_bool(state.can_previous)];
        let _: () = msg_send![next, setEnabled: to_bool(state.can_next)];
        let _: () = msg_send![seek, setEnabled: to_bool(state.can_seek)];

        let _: () = msg_send![like, setEnabled: to_bool(state.can_like)];
        let _: () = msg_send![like, setActive: to_bool(state.can_like && state.liked)];

        let _: () = msg_send![shuffle, setEnabled: to_bool(state.can_shuffle)];
        let shuffle_type = if state.shuffle {
            SHUFFLE_ITEMS
        } else {
            SHUFFLE_OFF
        };
        let _: () = msg_send![shuffle, setCurrentShuffleType: shuffle_type];

        // mediaremoted reads the transport state from MPNowPlayingInfoCenter, not
        // from the webview's Media Session. Without this a notch app can show the
        // track but no known play/pause state.
        let info: Id = msg_send![class!(MPNowPlayingInfoCenter), defaultCenter];
        let playback_state: usize = if state.playing {
            1 // MPNowPlayingPlaybackStatePlaying
        } else if state.position.is_some() {
            2 // MPNowPlayingPlaybackStatePaused
        } else {
            3 // MPNowPlayingPlaybackStateStopped
        };
        let _: () = msg_send![info, setPlaybackState: playback_state];

        // Keep WebKit's title/artwork: mutate the dictionary it published and only
        // refresh the timing keys. This gives the notch its progress bar now that
        // the webview no longer calls setPositionState on macOS (that call made
        // WebKit rewrite MPRemoteCommandCenter and drop the native commands).
        if let (Some(position), Some(duration)) = (state.position, state.duration) {
            if duration > 0.0 {
                let current: Id = msg_send![info, nowPlayingInfo];
                if !current.is_null() {
                    let mutable: Id = msg_send![current, mutableCopy];
                    if !mutable.is_null() {
                        let elapsed: Id = msg_send![
                            class!(NSNumber),
                            numberWithDouble: position.min(duration)
                        ];
                        let total: Id = msg_send![class!(NSNumber), numberWithDouble: duration];
                        let rate: Id = msg_send![
                            class!(NSNumber),
                            numberWithDouble: if state.playing { 1.0 } else { 0.0 }
                        ];
                        let _: () = msg_send![
                            mutable,
                            setObject: elapsed
                            forKey: ns_string(c"MPNowPlayingInfoPropertyElapsedPlaybackTime")
                        ];
                        let _: () = msg_send![
                            mutable,
                            setObject: total
                            forKey: ns_string(c"playbackDuration")
                        ];
                        let _: () = msg_send![
                            mutable,
                            setObject: rate
                            forKey: ns_string(c"MPNowPlayingInfoPropertyPlaybackRate")
                        ];
                        let _: () = msg_send![info, setNowPlayingInfo: mutable];
                        let _: () = msg_send![mutable, release];
                    }
                }
            }
        }
    }

    fn to_bool(value: bool) -> BOOL {
        if value {
            YES
        } else {
            NO
        }
    }

    unsafe fn ns_string(value: &CStr) -> Id {
        msg_send![class!(NSString), stringWithUTF8String: value.as_ptr()]
    }

    fn eval_media_event(app: &AppHandle, script: &str) {
        if let Some(window) = app.get_webview_window("main") {
            let _ = window.eval(script);
        }
    }

    unsafe fn attach_simple(command: Id, app: AppHandle, action: &'static str) {
        let handler = ConcreteBlock::new(move |_event: Id| -> isize {
            let script = format!("window.__jestyMediaEvent&&window.__jestyMediaEvent('{action}')");
            eval_media_event(&app, &script);
            SUCCESS
        })
        .copy();

        let _: () = msg_send![command, setEnabled: YES];
        let _token: Id = msg_send![command, addTargetWithHandler: &*handler];
        std::mem::forget(handler);
    }

    unsafe fn attach_seek(command: Id, app: AppHandle) {
        let handler = ConcreteBlock::new(move |event: Id| -> isize {
            if !event.is_null() {
                let position: f64 = msg_send![event, positionTime];
                if position.is_finite() && position >= 0.0 {
                    let script = format!(
                        "window.__jestyMediaEvent&&window.__jestyMediaEvent('seek',{position})"
                    );
                    eval_media_event(&app, &script);
                }
            }
            SUCCESS
        })
        .copy();

        let _: () = msg_send![command, setEnabled: YES];
        let _token: Id = msg_send![command, addTargetWithHandler: &*handler];
        std::mem::forget(handler);
    }

    unsafe fn attach_like(command: Id, app: AppHandle) {
        let handler = ConcreteBlock::new(move |event: Id| -> isize {
            let negative: BOOL = if !event.is_null() {
                msg_send![event, isNegative]
            } else {
                NO
            };
            let desired = negative == NO;
            let script = format!(
                "window.__jestyMediaEvent&&window.__jestyMediaEvent('like',{})",
                if desired { "true" } else { "false" }
            );
            eval_media_event(&app, &script);
            SUCCESS
        })
        .copy();

        let _: () = msg_send![command, setEnabled: YES];
        let _token: Id = msg_send![command, addTargetWithHandler: &*handler];
        std::mem::forget(handler);
    }

    unsafe fn attach_shuffle(command: Id, app: AppHandle) {
        let handler = ConcreteBlock::new(move |event: Id| -> isize {
            let shuffle_type: isize = if !event.is_null() {
                msg_send![event, shuffleType]
            } else {
                SHUFFLE_OFF
            };
            let enabled = shuffle_type != SHUFFLE_OFF;
            let script = format!(
                "window.__jestyMediaEvent&&window.__jestyMediaEvent('shuffle',{})",
                if enabled { "true" } else { "false" }
            );
            eval_media_event(&app, &script);
            SUCCESS
        })
        .copy();

        let _: () = msg_send![command, setEnabled: YES];
        let _token: Id = msg_send![command, addTargetWithHandler: &*handler];
        std::mem::forget(handler);
    }
}

#[cfg(not(target_os = "macos"))]
mod imp {
    use tauri::AppHandle;

    pub fn init(_app: &AppHandle) {}
    pub fn sync_state(_app: &AppHandle, _payload: &serde_json::Value) {}
    pub fn mark_paused(_app: &AppHandle) {}
}

pub use imp::{init, mark_paused, sync_state};
