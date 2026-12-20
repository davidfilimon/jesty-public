//! Publishes playback status to the local Discord client via Discord Rich
//! Presence IPC (`Listening to ...`) with zero external crate dependencies.

use serde_json::{json, Value};
use std::io::{self, Read, Write};
use std::sync::atomic::{AtomicU64, Ordering};
use std::sync::{Condvar, Mutex, OnceLock};
use std::thread::{self, JoinHandle};
use std::time::{Duration, Instant, SystemTime, UNIX_EPOCH};

const DISCORD_CLIENT_ID: &str = "1584291937031028830";
// No custom asset is uploaded to the Discord application, so use the public app
// icon through Discord's media proxy. Discord replaces this with an `mp:` URL.
const DISCORD_ASSET_URL: &str =
    "https://raw.githubusercontent.com/davidfilimon/jesty-public/main/jesty-desktop/src-tauri/icons/icon.png";
const MAX_FRAME_BYTES: usize = 64 * 1024;
const RETRY_INTERVAL: Duration = Duration::from_secs(15);
const IO_TIMEOUT: Duration = Duration::from_secs(2);
const SHUTDOWN_TIMEOUT: Duration = Duration::from_millis(1_500);

const OP_HANDSHAKE: u32 = 0;
const OP_FRAME: u32 = 1;
const OP_CLOSE: u32 = 2;
const OP_PING: u32 = 3;
const OP_PONG: u32 = 4;

#[derive(Clone, Debug)]
struct DiscordSnapshot {
    enabled: bool,
    playing: bool,
    title: String,
    artist: String,
    album: String,
    cover_url: String,
    position: f64,
    duration: f64,
    updated_at: Instant,
}

impl Default for DiscordSnapshot {
    fn default() -> Self {
        Self {
            enabled: true,
            playing: false,
            title: String::new(),
            artist: String::new(),
            album: String::new(),
            cover_url: String::new(),
            position: 0.0,
            duration: 0.0,
            updated_at: Instant::now(),
        }
    }
}

#[derive(Clone, Debug, PartialEq)]
struct PublishedActivity {
    title: String,
    artist: String,
    album: String,
    cover_url: String,
    start_secs: u64,
    duration_secs: f64,
    has_end: bool,
}

struct SharedState {
    snapshot: DiscordSnapshot,
    dirty: bool,
    shutdown: bool,
    finished: bool,
}

struct WorkerHandle {
    state: Mutex<SharedState>,
    cvar: Condvar,
    thread: Mutex<Option<JoinHandle<()>>>,
}

static WORKER: OnceLock<WorkerHandle> = OnceLock::new();
static NONCE: AtomicU64 = AtomicU64::new(1);

fn worker() -> &'static WorkerHandle {
    WORKER.get_or_init(|| {
        let handle = WorkerHandle {
            state: Mutex::new(SharedState {
                snapshot: DiscordSnapshot::default(),
                dirty: false,
                shutdown: false,
                finished: false,
            }),
            cvar: Condvar::new(),
            thread: Mutex::new(None),
        };
        if let Ok(mut guard) = handle.thread.lock() {
            let join = thread::Builder::new()
                .name("jesty-discord-rpc".to_string())
                .spawn(run_worker)
                .ok();
            *guard = join;
        }
        handle
    })
}

pub fn init() {
    let _ = worker();
}

pub fn sync_state(payload: &Value) {
    let handle = worker();
    let Ok(mut guard) = handle.state.lock() else {
        return;
    };
    if guard.shutdown {
        return;
    }

    let snap = &mut guard.snapshot;
    let mut changed = false;

    if let Some(value) = payload.get("discordPresence").and_then(|v| v.as_bool()) {
        if snap.enabled != value {
            snap.enabled = value;
            changed = true;
        }
    }
    if let Some(value) = payload.get("playing").and_then(|v| v.as_bool()) {
        if snap.playing != value {
            snap.playing = value;
            changed = true;
        }
    }
    if let Some(value) = payload.get("title").and_then(|v| v.as_str()) {
        if snap.title != value {
            snap.title = value.to_string();
            changed = true;
        }
    }
    if let Some(value) = payload.get("artist").and_then(|v| v.as_str()) {
        if snap.artist != value {
            snap.artist = value.to_string();
            changed = true;
        }
    }
    if let Some(value) = payload.get("album").and_then(|v| v.as_str()) {
        if snap.album != value {
            snap.album = value.to_string();
            changed = true;
        }
    }
    if let Some(value) = payload.get("coverUrl").and_then(|v| v.as_str()) {
        let next = normalize_cover_url(value);
        if snap.cover_url != next {
            snap.cover_url = next;
            changed = true;
        }
    }

    let mut time_updated = false;
    if let Some(value) = payload.get("position").and_then(|v| v.as_f64()) {
        if value.is_finite() {
            snap.position = value.max(0.0);
            time_updated = true;
        }
    }
    if let Some(value) = payload.get("duration").and_then(|v| v.as_f64()) {
        if value.is_finite() {
            snap.duration = value.max(0.0);
            time_updated = true;
        }
    }
    if changed || time_updated {
        snap.updated_at = Instant::now();
        guard.dirty = true;
        handle.cvar.notify_all();
    }
}

pub fn shutdown() {
    let Some(handle) = WORKER.get() else {
        return;
    };
    if let Ok(mut guard) = handle.state.lock() {
        guard.snapshot.enabled = false;
        guard.snapshot.playing = false;
        guard.dirty = true;
        guard.shutdown = true;
        handle.cvar.notify_all();
    }
    let join = handle
        .thread
        .lock()
        .ok()
        .and_then(|mut thread_guard| thread_guard.take());
    let finished = wait_for_worker_exit(handle);
    if finished {
        if let Some(join) = join {
            let _ = join.join();
        }
    }
}

fn wait_for_worker_exit(handle: &WorkerHandle) -> bool {
    let Ok(mut guard) = handle.state.lock() else {
        return false;
    };
    let deadline = Instant::now() + SHUTDOWN_TIMEOUT;
    loop {
        if guard.finished {
            return true;
        }
        let Some(remaining) = deadline.checked_duration_since(Instant::now()) else {
            return false;
        };
        match handle.cvar.wait_timeout(guard, remaining) {
            Ok((next_guard, result)) => {
                guard = next_guard;
                if result.timed_out() && !guard.finished {
                    return false;
                }
            }
            Err(_) => return false,
        }
    }
}

/// Marks the worker finished even if it exits early, so shutdown never hangs on
/// a slow or dead Discord client.
struct WorkerDone;

impl Drop for WorkerDone {
    fn drop(&mut self) {
        if let Some(handle) = WORKER.get() {
            if let Ok(mut guard) = handle.state.lock() {
                guard.finished = true;
                handle.cvar.notify_all();
            }
        }
    }
}

fn run_worker() {
    let _done = WorkerDone;
    let handle = worker();
    let mut client: Option<IpcSocket> = None;
    let mut published: Option<PublishedActivity> = None;
    let mut last_connect_attempt: Option<Instant> = None;
    let mut rejected_cover: Option<String> = None;

    loop {
        let (snapshot, shutting_down) = {
            let mut guard = match handle.state.lock() {
                Ok(guard) => guard,
                Err(_) => return,
            };

            loop {
                if guard.shutdown {
                    break (guard.snapshot.clone(), true);
                }
                if guard.dirty {
                    guard.dirty = false;
                    break (guard.snapshot.clone(), false);
                }

                let should_retry_connect = client.is_none()
                    && guard.snapshot.enabled
                    && guard.snapshot.playing
                    && !guard.snapshot.title.trim().is_empty();

                if should_retry_connect {
                    let wait_for = match last_connect_attempt {
                        Some(at) => RETRY_INTERVAL.saturating_sub(at.elapsed()),
                        None => Duration::ZERO,
                    };
                    if wait_for.is_zero() {
                        break (guard.snapshot.clone(), false);
                    }
                    let (next_guard, result) = match handle.cvar.wait_timeout(guard, wait_for) {
                        Ok(pair) => pair,
                        Err(_) => return,
                    };
                    guard = next_guard;
                    if result.timed_out() {
                        break (guard.snapshot.clone(), guard.shutdown);
                    }
                } else {
                    guard = match handle.cvar.wait(guard) {
                        Ok(next_guard) => next_guard,
                        Err(_) => return,
                    };
                }
            }
        };

        let active = snapshot.enabled && snapshot.playing && !snapshot.title.trim().is_empty();

        if !active {
            if let Some(conn) = client.as_mut() {
                if published.is_some() {
                    if send_clear_activity(conn).is_err() {
                        client = None;
                    }
                    published = None;
                }
                if !snapshot.enabled || shutting_down {
                    if let Some(mut closing) = client.take() {
                        let _ = closing.write_frame(OP_CLOSE, &[]);
                    }
                }
            } else {
                published = None;
            }
            last_connect_attempt = None;
            if shutting_down {
                return;
            }
            continue;
        }

        if client.is_none() {
            let can_try = last_connect_attempt
                .map(|at| at.elapsed() >= RETRY_INTERVAL)
                .unwrap_or(true);
            if !can_try {
                continue;
            }
            last_connect_attempt = Some(Instant::now());
            client = connect_and_handshake();
            published = None;
        }

        let Some(conn) = client.as_mut() else {
            continue;
        };

        let now_secs = SystemTime::now()
            .duration_since(UNIX_EPOCH)
            .unwrap_or_default()
            .as_secs_f64();
        let mut next = desired_activity(&snapshot, now_secs);
        if rejected_cover.as_deref() == Some(next.cover_url.as_str()) {
            next.cover_url.clear();
        }

        if should_publish(published.as_ref(), &next) {
            match send_set_activity(conn, &next) {
                Ok(()) => published = Some(next),
                Err(_) => {
                    if next.cover_url.is_empty() {
                        client = None;
                        published = None;
                    } else {
                        // An external cover can still be refused (slow CDN, bad
                        // image). Keep the activity alive with the app icon.
                        rejected_cover = Some(next.cover_url.clone());
                        let mut fallback = next;
                        fallback.cover_url.clear();
                        match send_set_activity(conn, &fallback) {
                            Ok(()) => published = Some(fallback),
                            Err(_) => {
                                client = None;
                                published = None;
                            }
                        }
                    }
                }
            }
        }
    }
}

fn should_publish(previous: Option<&PublishedActivity>, next: &PublishedActivity) -> bool {
    let Some(prev) = previous else {
        return true;
    };
    if prev.title != next.title
        || prev.artist != next.artist
        || prev.album != next.album
        || prev.cover_url != next.cover_url
        || prev.has_end != next.has_end
    {
        return true;
    }
    if (prev.duration_secs - next.duration_secs).abs() >= 1.5 {
        return true;
    }
    (prev.start_secs as i64 - next.start_secs as i64).abs() >= 3
}

fn desired_activity(snapshot: &DiscordSnapshot, now_secs: f64) -> PublishedActivity {
    let elapsed_since_update = if snapshot.playing {
        snapshot.updated_at.elapsed().as_secs_f64()
    } else {
        0.0
    };
    let effective_pos = (snapshot.position + elapsed_since_update).max(0.0);
    let has_end = snapshot.duration > 0.0;
    let clamped_pos = if has_end {
        effective_pos.min(snapshot.duration)
    } else {
        effective_pos
    };
    let start_secs = (now_secs - clamped_pos).round().max(0.0) as u64;

    PublishedActivity {
        title: snapshot.title.trim().to_string(),
        artist: snapshot.artist.trim().to_string(),
        album: snapshot.album.trim().to_string(),
        cover_url: snapshot.cover_url.clone(),
        start_secs,
        duration_secs: snapshot.duration.max(0.0),
        has_end,
    }
}

fn normalize_cover_url(value: &str) -> String {
    let trimmed = value.trim();
    // Discord rejects the whole SET_ACTIVITY with an ERROR for asset URLs over
    // 256 characters, which made Rich Presence disappear instead of falling
    // back to the app icon.
    if trimmed.len() <= 256
        && trimmed.starts_with("https://")
        && trimmed.bytes().all(|byte| (0x21..=0x7e).contains(&byte))
    {
        trimmed.to_string()
    } else {
        String::new()
    }
}

fn build_activity_payload(activity: &PublishedActivity) -> Value {
    let details = clip_field(&activity.title, 128).unwrap_or_else(|| "Jesty".to_string());
    let state = clip_field(&activity.artist, 128);
    let large_text = clip_field(&activity.album, 128).unwrap_or_else(|| "Jesty".to_string());
    let large_image = if activity.cover_url.is_empty() {
        DISCORD_ASSET_URL
    } else {
        activity.cover_url.as_str()
    };

    let mut timestamps = json!({
        "start": activity.start_secs,
    });
    if activity.has_end && activity.duration_secs > 0.0 {
        let end_secs = (activity.start_secs as f64 + activity.duration_secs).round() as u64;
        if let Some(obj) = timestamps.as_object_mut() {
            obj.insert("end".to_string(), json!(end_secs));
        }
    }

    let mut body = serde_json::Map::new();
    body.insert("type".to_string(), json!(2)); // Listening
    body.insert("details".to_string(), json!(details));
    if let Some(state_text) = state {
        body.insert("state".to_string(), json!(state_text));
    }
    // Show the song title in the compact status line; the artist stays on the
    // activity card's second line.
    body.insert("status_display_type".to_string(), json!(2)); // Listening to <title>
    body.insert("timestamps".to_string(), timestamps);
    body.insert(
        "assets".to_string(),
        json!({
            "large_image": large_image,
            "large_text": large_text,
        }),
    );

    json!({
        "cmd": "SET_ACTIVITY",
        "args": {
            "pid": std::process::id(),
            "activity": Value::Object(body),
        },
        "nonce": next_nonce(),
    })
}

fn send_set_activity(conn: &mut IpcSocket, activity: &PublishedActivity) -> io::Result<()> {
    let payload = build_activity_payload(activity);
    let bytes = serde_json::to_vec(&payload).map_err(io::Error::other)?;
    conn.write_frame(OP_FRAME, &bytes)?;
    drain_reply(conn)
}

fn send_clear_activity(conn: &mut IpcSocket) -> io::Result<()> {
    let payload = json!({
        "cmd": "SET_ACTIVITY",
        "args": {
            "pid": std::process::id(),
            "activity": Value::Null,
        },
        "nonce": next_nonce(),
    });
    let bytes = serde_json::to_vec(&payload).map_err(io::Error::other)?;
    conn.write_frame(OP_FRAME, &bytes)?;
    drain_reply(conn)
}

fn connect_and_handshake() -> Option<IpcSocket> {
    let mut conn = IpcSocket::connect()?;
    let handshake = json!({
        "v": 1,
        "client_id": DISCORD_CLIENT_ID,
    });
    let bytes = serde_json::to_vec(&handshake).ok()?;
    conn.write_frame(OP_HANDSHAKE, &bytes).ok()?;
    for _ in 0..8 {
        let (opcode, reply) = conn.read_frame().ok()?;
        if opcode == OP_CLOSE {
            return None;
        }
        if opcode == OP_PING {
            let _ = conn.write_frame(OP_PONG, &reply);
            continue;
        }
        let Ok(parsed) = serde_json::from_slice::<Value>(&reply) else {
            continue;
        };
        match parsed.get("evt").and_then(|v| v.as_str()) {
            Some("ERROR") => return None,
            Some("READY") => return Some(conn),
            _ => continue,
        }
    }
    None
}

fn drain_reply(conn: &mut IpcSocket) -> io::Result<()> {
    loop {
        let (opcode, reply) = conn.read_frame()?;
        match opcode {
            OP_CLOSE => {
                return Err(io::Error::new(
                    io::ErrorKind::ConnectionReset,
                    "discord closed ipc",
                ));
            }
            OP_PING => {
                conn.write_frame(OP_PONG, &reply)?;
            }
            OP_PONG => {}
            _ => {
                if let Ok(parsed) = serde_json::from_slice::<Value>(&reply) {
                    if parsed.get("evt").and_then(|v| v.as_str()) == Some("ERROR") {
                        return Err(io::Error::other("discord ipc returned error"));
                    }
                }
                return Ok(());
            }
        }
    }
}

fn next_nonce() -> String {
    let id = NONCE.fetch_add(1, Ordering::Relaxed);
    format!("jesty-{id}")
}

/// Discord requires presence strings to be 2..=128 characters. Empty strings
/// are omitted; 1-character titles such as "i" are padded with a trailing space.
fn clip_field(raw: &str, max_bytes: usize) -> Option<String> {
    let trimmed = raw.trim();
    if trimmed.is_empty() {
        return None;
    }
    let mut end = trimmed.len().min(max_bytes);
    while !trimmed.is_char_boundary(end) {
        end -= 1;
    }
    let mut out = trimmed[..end].to_string();
    if out.chars().count() == 1 {
        out.push(' ');
    }
    Some(out)
}

struct IpcSocket {
    #[cfg(unix)]
    stream: std::os::unix::net::UnixStream,
    #[cfg(windows)]
    stream: std::fs::File,
}

impl IpcSocket {
    #[cfg(unix)]
    fn connect() -> Option<Self> {
        use std::os::unix::net::UnixStream;
        use std::path::PathBuf;

        let mut dirs: Vec<PathBuf> = Vec::new();
        for key in ["XDG_RUNTIME_DIR", "TMPDIR", "TMP", "TEMP"] {
            if let Some(val) = std::env::var_os(key) {
                let path = PathBuf::from(val);
                if !dirs.contains(&path) {
                    dirs.push(path);
                }
            }
        }
        let fallback = PathBuf::from("/tmp");
        if !dirs.contains(&fallback) {
            dirs.push(fallback);
        }

        for dir in &dirs {
            for suffix in ["", "app/com.discordapp.Discord", "snap.discord"] {
                let base = if suffix.is_empty() {
                    dir.clone()
                } else {
                    dir.join(suffix)
                };
                for idx in 0..10 {
                    let candidate = base.join(format!("discord-ipc-{idx}"));
                    if let Ok(stream) = UnixStream::connect(&candidate) {
                        let _ = stream.set_read_timeout(Some(IO_TIMEOUT));
                        let _ = stream.set_write_timeout(Some(IO_TIMEOUT));
                        return Some(Self { stream });
                    }
                }
            }
        }
        None
    }

    #[cfg(windows)]
    fn connect() -> Option<Self> {
        use std::fs::OpenOptions;

        for idx in 0..10 {
            let pipe = format!(r"\\.\pipe\discord-ipc-{idx}");
            if let Ok(stream) = OpenOptions::new().read(true).write(true).open(&pipe) {
                return Some(Self { stream });
            }
        }
        None
    }

    fn write_frame(&mut self, opcode: u32, payload: &[u8]) -> io::Result<()> {
        let mut header = [0u8; 8];
        header[..4].copy_from_slice(&opcode.to_le_bytes());
        header[4..].copy_from_slice(&(payload.len() as u32).to_le_bytes());
        self.stream.write_all(&header)?;
        if !payload.is_empty() {
            self.stream.write_all(payload)?;
        }
        self.stream.flush()
    }

    fn read_frame(&mut self) -> io::Result<(u32, Vec<u8>)> {
        let mut header = [0u8; 8];
        self.stream.read_exact(&mut header)?;
        let opcode = u32::from_le_bytes([header[0], header[1], header[2], header[3]]);
        let len = u32::from_le_bytes([header[4], header[5], header[6], header[7]]) as usize;
        if len > MAX_FRAME_BYTES {
            return Err(io::Error::new(
                io::ErrorKind::InvalidData,
                "discord ipc frame too large",
            ));
        }
        let mut buf = vec![0u8; len];
        if len > 0 {
            self.stream.read_exact(&mut buf)?;
        }
        Ok((opcode, buf))
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn pads_single_char_fields_and_truncates_utf8_safely() {
        assert_eq!(clip_field("", 128), None);
        assert_eq!(clip_field("   ", 128), None);
        assert_eq!(clip_field("i", 128), Some("i ".to_string()));
        let emojis = "🎵".repeat(40); // 160 bytes
        let clipped = clip_field(&emojis, 128).expect("clipped");
        assert!(clipped.len() <= 128);
        assert!(clipped.is_char_boundary(clipped.len()));
    }

    #[test]
    fn builds_listening_activity_with_timestamps_and_asset() {
        let activity = PublishedActivity {
            title: "CIRCUS MAXIMUS".to_string(),
            artist: "Travis Scott, The Weeknd, Swae Lee".to_string(),
            album: "UTOPIA".to_string(),
            cover_url: String::new(),
            start_secs: 1_700_000_000,
            duration_secs: 258.0,
            has_end: true,
        };
        let payload = build_activity_payload(&activity);
        assert_eq!(payload["cmd"], "SET_ACTIVITY");
        assert_eq!(payload["args"]["activity"]["type"], 2);
        assert_eq!(payload["args"]["activity"]["status_display_type"], 2);
        assert_eq!(payload["args"]["activity"]["details"], "CIRCUS MAXIMUS");
        assert_eq!(
            payload["args"]["activity"]["state"],
            "Travis Scott, The Weeknd, Swae Lee"
        );
        assert_eq!(
            payload["args"]["activity"]["timestamps"]["start"],
            1_700_000_000
        );
        assert_eq!(
            payload["args"]["activity"]["timestamps"]["end"],
            1_700_000_258
        );
        assert_eq!(
            payload["args"]["activity"]["assets"]["large_image"],
            DISCORD_ASSET_URL
        );
        assert_eq!(
            payload["args"]["activity"]["assets"]["large_text"],
            "UTOPIA"
        );
    }

    #[test]
    fn uses_the_cover_url_when_one_is_published() {
        let activity = PublishedActivity {
            title: "Out My Way".to_string(),
            artist: "Juice WRLD".to_string(),
            album: "Death Race For Love".to_string(),
            cover_url: "https://cdn-images.dzcdn.net/images/cover/example/1000x1000.jpg"
                .to_string(),
            start_secs: 1_700_000_000,
            duration_secs: 157.0,
            has_end: true,
        };
        let payload = build_activity_payload(&activity);
        assert_eq!(
            payload["args"]["activity"]["assets"]["large_image"],
            "https://cdn-images.dzcdn.net/images/cover/example/1000x1000.jpg"
        );
        assert_eq!(
            payload["args"]["activity"]["assets"]["large_text"],
            "Death Race For Love"
        );
        assert_eq!(normalize_cover_url("http://example.com/a.jpg"), "");
        assert_eq!(normalize_cover_url("javascript:alert(1)"), "");
        let prefix = "https://cdn.example.com/";
        let longest = format!("{prefix}{}", "a".repeat(256 - prefix.len()));
        assert_eq!(longest.len(), 256);
        assert_eq!(normalize_cover_url(&longest), longest);
        let too_long = format!("{prefix}{}", "a".repeat(257 - prefix.len()));
        assert_eq!(too_long.len(), 257);
        assert_eq!(normalize_cover_url(&too_long), "");
    }

    #[test]
    fn uses_title_as_status_when_the_artist_is_missing() {
        let activity = PublishedActivity {
            title: "Solo Track".to_string(),
            artist: String::new(),
            album: String::new(),
            cover_url: String::new(),
            start_secs: 1_700_000_000,
            duration_secs: 0.0,
            has_end: false,
        };
        let payload = build_activity_payload(&activity);
        let body = &payload["args"]["activity"];
        assert!(body.get("state").is_none());
        assert_eq!(body["status_display_type"], 2);
        assert_eq!(body["details"], "Solo Track");
        assert!(body["timestamps"].get("end").is_none());
    }

    #[test]
    fn ignores_small_drift_but_detects_seek_or_track_change() {
        let base = PublishedActivity {
            title: "Empty".to_string(),
            artist: "Juice WRLD".to_string(),
            album: "Death Race For Love".to_string(),
            cover_url: String::new(),
            start_secs: 1_700_000_000,
            duration_secs: 248.0,
            has_end: true,
        };
        let drift = PublishedActivity {
            start_secs: 1_700_000_001,
            ..base.clone()
        };
        assert!(!should_publish(Some(&base), &drift));

        let seeked = PublishedActivity {
            start_secs: 1_700_000_015,
            ..base.clone()
        };
        assert!(should_publish(Some(&base), &seeked));

        let next_song = PublishedActivity {
            title: "Maze".to_string(),
            ..base.clone()
        };
        assert!(should_publish(Some(&base), &next_song));
    }
}
