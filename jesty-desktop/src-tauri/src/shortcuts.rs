//! Global keyboard shortcuts synced from the UI keybind settings.
//!
//! The UI stores the shortcuts in localStorage and POSTs them to `/__keybinds/*`.
//! This module turns the W3C `KeyboardEvent.code` names into native global
//! shortcuts, so playback and the mini player respond even when Jesty is in the
//! background or only its tray icon is visible.

use serde_json::{json, Map, Value};
use std::collections::HashSet;
use std::sync::atomic::{AtomicBool, AtomicU64, Ordering};
use std::sync::Mutex;
use std::thread;
use std::time::Duration;
use tauri::plugin::TauriPlugin;
use tauri::{AppHandle, Manager};
use tauri_plugin_global_shortcut::{
    Code, GlobalShortcutExt, Modifiers, Shortcut, ShortcutEvent, ShortcutState,
};

const VOLUME_REPEAT_INTERVAL: Duration = Duration::from_millis(120);
const VOLUME_REPEAT_STEPS: usize = 50;

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
enum Action {
    PlayPause,
    Previous,
    Next,
    ToggleMiniPlayer,
    VolumeUp,
    VolumeDown,
}

impl Action {
    const ALL: [Action; 6] = [
        Action::PlayPause,
        Action::Previous,
        Action::Next,
        Action::ToggleMiniPlayer,
        Action::VolumeUp,
        Action::VolumeDown,
    ];

    fn id(self) -> &'static str {
        match self {
            Action::PlayPause => "playPause",
            Action::Previous => "previous",
            Action::Next => "next",
            Action::ToggleMiniPlayer => "toggleMiniPlayer",
            Action::VolumeUp => "volumeUp",
            Action::VolumeDown => "volumeDown",
        }
    }

    fn media_event(self) -> Option<&'static str> {
        match self {
            Action::PlayPause => Some("toggle"),
            Action::Previous => Some("previous"),
            Action::Next => Some("next"),
            Action::VolumeUp => Some("volumeUp"),
            Action::VolumeDown => Some("volumeDown"),
            Action::ToggleMiniPlayer => None,
        }
    }
}

/// Synchronizes unregister/re-register calls coming from the main and mini
/// webviews, which can both hold the keybind settings hook.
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

/// Replaces the active global shortcuts with the bindings from the UI payload.
pub fn sync(app: &AppHandle, payload: &Value) -> Result<Value, String> {
    let bindings = payload
        .get("bindings")
        .and_then(Value::as_object)
        .ok_or_else(|| "expected a bindings object".to_string())?;

    let _guard = SYNC_LOCK.lock().unwrap_or_else(|error| error.into_inner());
    stop_volume_repeat(Action::VolumeUp);
    stop_volume_repeat(Action::VolumeDown);

    let mut errors: Vec<Value> = Vec::new();
    if let Err(error) = app.global_shortcut().unregister_all() {
        errors.push(json!({ "error": error.to_string() }));
    }

    let (resolved, mut parse_errors) = resolve_bindings(bindings);
    errors.append(&mut parse_errors);
    *LAST_BINDINGS
        .lock()
        .unwrap_or_else(|error| error.into_inner()) = resolved.clone();

    let (registered, mut register_errors) = if SUSPENDED.load(Ordering::SeqCst) {
        (Vec::new(), Vec::new())
    } else {
        register_locked(app, &resolved)
    };
    errors.append(&mut register_errors);

    Ok(json!({
        "registered": registered,
        "errors": errors,
    }))
}

fn register_locked(
    app: &AppHandle,
    resolved: &[(Action, Shortcut)],
) -> (Vec<&'static str>, Vec<Value>) {
    let manager = app.global_shortcut();
    let mut registered = Vec::new();
    let mut errors = Vec::new();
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
    let _ = app.global_shortcut().unregister_all();
    register_locked(app, &resolved);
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
    if action == Action::ToggleMiniPlayer {
        let _ = crate::mini::toggle(app);
    }
}

fn dispatch_media_event(app: &AppHandle, event: &'static str) {
    if let Some(window) = app.get_webview_window("main") {
        let _ = window.eval(&format!(
            "window.__jestyMediaEvent&&window.__jestyMediaEvent('{event}')"
        ));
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
            "toggleMiniPlayer": null,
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
        assert_eq!(Action::ToggleMiniPlayer.media_event(), None);
    }
}
