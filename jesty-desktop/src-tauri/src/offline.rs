//! Offline downloads for the desktop app.
//!
//! The packaged UI is served from a loopback HTTP server, so the shell can expose
//! playlist downloads on the same origin (`/__offline/*`). Files are written to a
//! folder the user chooses in Profile, and playback streams them back with byte
//! ranges so seeking keeps working. The browser build never reaches these routes;
//! it stores downloads in Cache Storage instead.

use serde::{Deserialize, Serialize};
use std::collections::BTreeMap;
use std::ffi::OsString;
use std::fs::{self, File};
use std::io::{self, Read, Seek, SeekFrom, Write};
use std::path::{Component, Path, PathBuf};
use std::sync::Mutex;
use tauri::{AppHandle, Manager};
use tiny_http::{Header, Method, Request, Response, ResponseBox, StatusCode};

/// Serializes choosing a file name and publishing the completed upload, so two
/// concurrent downloads with the same sanitized name cannot overwrite each other.
static STORE_GATE: Mutex<()> = Mutex::new(());

#[derive(Default, Serialize, Deserialize)]
struct Settings {
    #[serde(default, rename = "downloadDir")]
    download_dir: Option<PathBuf>,
}

#[derive(Clone, Serialize, Deserialize)]
struct Entry {
    path: PathBuf,
    name: String,
    size: u64,
    /// Stable hash of the account + server that downloaded this entry.
    #[serde(default)]
    scope: String,
}

#[derive(Default, Serialize, Deserialize)]
struct Index {
    #[serde(default)]
    songs: BTreeMap<String, Entry>,
}

pub struct OfflineState {
    settings_path: PathBuf,
    index_path: PathBuf,
    default_dir: PathBuf,
    home_dir: PathBuf,
    settings: Mutex<Settings>,
    index: Mutex<Index>,
}

impl OfflineState {
    pub fn new(app: &AppHandle) -> io::Result<Self> {
        let config_dir = app
            .path()
            .app_config_dir()
            .map_err(|error| io::Error::other(error.to_string()))?;
        fs::create_dir_all(&config_dir)?;

        let default_dir = app
            .path()
            .audio_dir()
            .or_else(|_| app.path().app_data_dir())
            .map_err(|error| io::Error::other(error.to_string()))?
            .join("Jesty");

        let home_dir = app
            .path()
            .home_dir()
            .map_err(|error| io::Error::other(error.to_string()))?;
        let home_dir = fs::canonicalize(&home_dir).unwrap_or(home_dir);

        let settings_path = config_dir.join("offline.json");
        let index_path = config_dir.join("offline-index.json");

        let mut settings = read_json::<Settings>(&settings_path).unwrap_or_default();
        // A config file left by an older build (or edited by hand) must not keep
        // pointing outside the home directory.
        if let Some(directory) = settings.download_dir.clone() {
            let allowed = fs::canonicalize(&directory).ok().filter(|canonical| {
                canonical.is_dir() && canonical != &home_dir && canonical.starts_with(&home_dir)
            });
            settings.download_dir = allowed;
        }
        let index = read_json::<Index>(&index_path).unwrap_or_default();

        Ok(Self {
            settings_path,
            index_path,
            default_dir,
            home_dir,
            settings: Mutex::new(settings),
            index: Mutex::new(index),
        })
    }

    fn location(&self) -> PathBuf {
        self.settings
            .lock()
            .expect("offline settings lock")
            .download_dir
            .clone()
            .unwrap_or_else(|| self.default_dir.clone())
    }

    fn set_location(&self, path: PathBuf) -> io::Result<PathBuf> {
        let validated = validate_download_dir(&path, &self.home_dir)
            .map_err(|message| io::Error::new(io::ErrorKind::InvalidInput, message))?;
        let mut settings = self.settings.lock().expect("offline settings lock");
        settings.download_dir = Some(validated.clone());
        write_json(&self.settings_path, &*settings)?;
        Ok(validated)
    }

    fn usage(&self, scope: &str) -> (usize, u64) {
        let index = self.index.lock().expect("offline index lock");
        let mine = index.songs.values().filter(|entry| entry.scope == scope);
        let mut count = 0usize;
        let mut bytes = 0u64;
        for entry in mine {
            count += 1;
            bytes = bytes.saturating_add(entry.size);
        }
        (count, bytes)
    }

    fn entry(&self, scope: &str, id: &str) -> Option<Entry> {
        self.index
            .lock()
            .expect("offline index lock")
            .songs
            .get(&index_key(scope, id))
            .cloned()
    }

    fn store(
        &self,
        scope: &str,
        id: &str,
        name: &str,
        reader: &mut dyn Read,
        limit: u64,
    ) -> io::Result<Entry> {
        // Revalidate on every write too: the chosen folder could have been
        // replaced by a symlink after it was configured.
        let directory = validate_download_dir(&self.location(), &self.home_dir)
            .map_err(|message| io::Error::new(io::ErrorKind::InvalidInput, message))?;

        // A per-upload temporary name so two concurrent uploads of the same song
        // cannot clobber each other's half-written file.
        let temporary = directory.join(format!(".{id}.{}.part", unique_token()));

        let result = (|| -> io::Result<(u64, PathBuf, String)> {
            let mut file = File::create(&temporary)?;
            // Read one byte past the limit so an oversized chunked upload is
            // rejected instead of silently stored truncated.
            let mut limited = reader.take(limit.saturating_add(1));
            let written = io::copy(&mut limited, &mut file)?;
            if written > limit {
                return Err(io::Error::new(
                    io::ErrorKind::InvalidInput,
                    "file too large",
                ));
            }
            if written == 0 {
                return Err(io::Error::new(
                    io::ErrorKind::InvalidData,
                    "the uploaded file was empty",
                ));
            }
            file.flush()?;
            drop(file);
            // Another process could swap the folder for a symlink while the body
            // was streaming; verify the canonical directory again before publishing.
            let current = validate_download_dir(&self.location(), &self.home_dir)
                .map_err(|message| io::Error::new(io::ErrorKind::InvalidInput, message))?;
            if current != directory {
                return Err(io::Error::new(
                    io::ErrorKind::PermissionDenied,
                    "the download folder changed while saving",
                ));
            }
            // Pick the name and publish under one lock so two parallel downloads
            // with the same sanitized name cannot both claim it and overwrite
            // each other.
            let _publish = STORE_GATE
                .lock()
                .unwrap_or_else(|poisoned| poisoned.into_inner());
            let file_name = unique_file_name(&directory, scope, id, name, &self.index);
            let target = directory.join(&file_name);
            fs::rename(&temporary, &target)?;
            Ok((written, target, file_name))
        })();

        let (size, target, file_name) = match result {
            Ok(published) => published,
            Err(error) => {
                let _ = fs::remove_file(&temporary);
                return Err(error);
            }
        };

        let entry = Entry {
            path: target,
            name: file_name,
            size,
            scope: scope.to_string(),
        };

        let mut index = self.index.lock().expect("offline index lock");
        index.songs.insert(index_key(scope, id), entry.clone());
        write_json(&self.index_path, &*index)?;
        Ok(entry)
    }

    fn remove(&self, scope: &str, id: &str) -> io::Result<()> {
        let entry = {
            let mut index = self.index.lock().expect("offline index lock");
            let entry = index.songs.remove(&index_key(scope, id));
            write_json(&self.index_path, &*index)?;
            entry
        };

        if let Some(entry) = entry {
            if entry.path.is_absolute()
                && fs::canonicalize(&entry.path)
                    .ok()
                    .is_some_and(|path| path.starts_with(&self.home_dir))
            {
                let _ = fs::remove_file(&entry.path);
            }
        }
        Ok(())
    }
}

pub fn init(app: &AppHandle) -> io::Result<()> {
    app.manage(OfflineState::new(app)?);
    Ok(())
}

pub fn route(
    method: &Method,
    path: &str,
    raw_url: &str,
    request: &mut Request,
    app: &AppHandle,
) -> Option<ResponseBox> {
    if !path.starts_with("/__offline/") {
        return None;
    }

    // Every route below requires both the loopback/origin checks and the
    // per-launch webview token.
    if !crate::offline_request_allowed(request, raw_url) {
        return Some(forbidden());
    }

    let Some(scope) = scope_from_request(raw_url) else {
        return Some(
            json(
                400,
                serde_json::json!({ "error": "account and server scope are required" }),
            )
            .boxed(),
        );
    };

    let state = app.try_state::<OfflineState>()?;

    match (method, path) {
        (Method::Get, "/__offline/config") => Some(config_response(&state, &scope)),
        (Method::Put, "/__offline/config") => Some(update_config(&state, request)),
        (Method::Get, "/__offline/usage") => {
            let (count, bytes) = state.usage(&scope);
            Some(json(200, serde_json::json!({ "count": count, "bytes": bytes })).boxed())
        }
        _ => {
            let Some(id) = path.strip_prefix("/__offline/songs/") else {
                return Some(json(404, serde_json::json!({ "error": "unknown route" })).boxed());
            };
            if id.is_empty() || id.contains('/') || !valid_id(id) {
                return Some(json(400, serde_json::json!({ "error": "invalid song id" })).boxed());
            }

            match method {
                Method::Get | Method::Head => Some(serve_song(&state, &scope, id, method, request)),
                Method::Post | Method::Put => {
                    let name = query_param(raw_url, "name").unwrap_or_else(|| format!("{id}.bin"));
                    let content_type = request
                        .headers()
                        .iter()
                        .find(|header| header.field.equiv("Content-Type"))
                        .map(|header| header.value.as_str().to_string());
                    let Some(file_name) = audio_file_name(&name, id, content_type.as_deref())
                    else {
                        return Some(
                            json(
                                400,
                                serde_json::json!({
                                    "error": "Only audio files can be downloaded."
                                }),
                            )
                            .boxed(),
                        );
                    };
                    Some(upload_song(&state, &scope, id, &file_name, request))
                }
                Method::Delete => match state.remove(&scope, id) {
                    Ok(()) => Some(json(200, serde_json::json!({ "removed": true })).boxed()),
                    Err(error) => {
                        Some(json(500, serde_json::json!({ "error": error.to_string() })).boxed())
                    }
                },
                _ => Some(json(405, serde_json::json!({ "error": "method not allowed" })).boxed()),
            }
        }
    }
}

fn config_response(state: &OfflineState, scope: &str) -> ResponseBox {
    let location = state.location();
    let (count, bytes) = state.usage(scope);
    json(
        200,
        serde_json::json!({
            "configurable": true,
            "platform": std::env::consts::OS,
            "location": location,
            "defaultLocation": state.default_dir,
            "songCount": count,
            "bytes": bytes,
        }),
    )
    .boxed()
}

fn update_config(state: &OfflineState, request: &mut Request) -> ResponseBox {
    let mut body = String::new();
    if request
        .as_reader()
        .take(8 * 1024)
        .read_to_string(&mut body)
        .is_err()
    {
        return json(400, serde_json::json!({ "error": "could not read body" })).boxed();
    }

    #[derive(Deserialize)]
    struct Update {
        location: String,
    }

    let update: Update = match serde_json::from_str(&body) {
        Ok(update) => update,
        Err(_) => return json(400, serde_json::json!({ "error": "invalid JSON" })).boxed(),
    };

    let trimmed = update.location.trim();
    let candidate = PathBuf::from(trimmed);
    if trimmed.is_empty() || !candidate.is_absolute() {
        return json(
            400,
            serde_json::json!({ "error": "Choose an absolute folder path." }),
        )
        .boxed();
    }

    match state.set_location(candidate) {
        Ok(location) => json(
            200,
            serde_json::json!({
                "configurable": true,
                "location": location,
                "defaultLocation": state.default_dir,
            }),
        )
        .boxed(),
        Err(error) => json(
            400,
            serde_json::json!({ "error": format!("That folder cannot be used: {error}") }),
        )
        .boxed(),
    }
}

fn upload_song(
    state: &OfflineState,
    scope: &str,
    id: &str,
    name: &str,
    request: &mut Request,
) -> ResponseBox {
    const MAX_BYTES: u64 = 512 * 1024 * 1024;
    if request
        .body_length()
        .is_some_and(|length| length as u64 > MAX_BYTES)
    {
        return json(
            413,
            serde_json::json!({ "error": "That file is too large." }),
        )
        .boxed();
    }

    let reader = request.as_reader();
    match state.store(scope, id, name, reader, MAX_BYTES) {
        Ok(entry) => json(
            201,
            serde_json::json!({
                "id": id,
                "name": entry.name,
                "size": entry.size,
                "path": entry.path,
            }),
        )
        .boxed(),
        Err(error) => {
            let status = match error.kind() {
                io::ErrorKind::InvalidInput => 413,
                io::ErrorKind::InvalidData => 400,
                _ => 500,
            };
            json(status, serde_json::json!({ "error": error.to_string() })).boxed()
        }
    }
}

fn serve_song(
    state: &OfflineState,
    scope: &str,
    id: &str,
    method: &Method,
    request: &Request,
) -> ResponseBox {
    let Some(entry) = state.entry(scope, id) else {
        return json(
            404,
            serde_json::json!({ "error": "song is not downloaded" }),
        )
        .boxed();
    };

    // Never stream a legacy or hand-edited index entry that is not an audio file.
    if !has_allowed_audio_extension(&entry.name)
        || !entry
            .path
            .extension()
            .and_then(|value| value.to_str())
            .is_some_and(allowed_audio_extension)
    {
        return json(
            404,
            serde_json::json!({ "error": "unsupported audio format" }),
        )
        .boxed();
    }

    // Resolve the stored path and refuse symlinks or anything outside the home
    // directory: a planted link or a hand-edited index entry must not expose
    // arbitrary files on disk through the loopback server.
    let direct = fs::symlink_metadata(&entry.path);
    if !direct.is_ok_and(|metadata| metadata.file_type().is_file()) {
        return json(404, serde_json::json!({ "error": "the file is missing" })).boxed();
    }
    let resolved = match fs::canonicalize(&entry.path) {
        Ok(path) if path.starts_with(&state.home_dir) => path,
        _ => return json(404, serde_json::json!({ "error": "the file is missing" })).boxed(),
    };
    if !resolved
        .extension()
        .and_then(|value| value.to_str())
        .is_some_and(allowed_audio_extension)
    {
        return json(
            404,
            serde_json::json!({ "error": "unsupported audio format" }),
        )
        .boxed();
    }

    let metadata = match fs::metadata(&resolved) {
        Ok(metadata) if metadata.is_file() => metadata,
        _ => return json(404, serde_json::json!({ "error": "the file is missing" })).boxed(),
    };
    let length = metadata.len();
    let content_type = crate::mime_for(&entry.name);

    if method == &Method::Head {
        let mut response = Response::empty(StatusCode(200))
            // Keep the Content-Length on a HEAD response too; the default 32 KiB
            // chunked threshold would drop it for a large file.
            .with_chunked_threshold(usize::MAX)
            .with_header(header("Content-Type", content_type))
            .with_header(header("Content-Length", &length.to_string()))
            .with_header(header("Accept-Ranges", "bytes"));
        response.add_header(header("Cache-Control", "no-store"));
        return response.boxed();
    }

    let range = request
        .headers()
        .iter()
        .find(|header| header.field.equiv("Range"))
        .map(|header| header.value.as_str().to_string());

    match range
        .as_deref()
        .and_then(|value| parse_range(value, length))
    {
        Some(Ok((start, end))) => {
            let count = end - start + 1;
            let mut file = match File::open(&resolved) {
                Ok(file) => file,
                Err(error) => {
                    return json(500, serde_json::json!({ "error": error.to_string() })).boxed()
                }
            };
            if file.seek(SeekFrom::Start(start)).is_err() {
                return json(
                    500,
                    serde_json::json!({ "error": "could not read the file" }),
                )
                .boxed();
            }
            let headers = vec![
                header("Content-Type", content_type),
                header("Accept-Ranges", "bytes"),
                header("Content-Range", &format!("bytes {start}-{end}/{length}")),
                header("Cache-Control", "no-store"),
            ];
            Response::new(
                StatusCode(206),
                headers,
                file.take(count),
                Some(count as usize),
                None,
            )
            // Keep Content-Length so the <audio> element can seek; a chunked
            // response has no length and range playback breaks.
            .with_chunked_threshold(usize::MAX)
            .boxed()
        }
        Some(Err(())) => json(
            416,
            serde_json::json!({ "error": "requested range is not available" }),
        )
        .boxed(),
        None => match File::open(&resolved) {
            Ok(file) => Response::new(
                StatusCode(200),
                vec![
                    header("Content-Type", content_type),
                    header("Accept-Ranges", "bytes"),
                    header("Cache-Control", "no-store"),
                ],
                file,
                Some(length as usize),
                None,
            )
            .with_chunked_threshold(usize::MAX)
            .boxed(),
            Err(error) => json(500, serde_json::json!({ "error": error.to_string() })).boxed(),
        },
    }
}

/// Parses a single `bytes=` range. Returns `None` when the header is absent or
/// cannot be understood (the caller then sends the whole file), and `Some(Err)`
/// when the range is syntactically valid but outside the file.
fn parse_range(value: &str, length: u64) -> Option<Result<(u64, u64), ()>> {
    if length == 0 {
        return Some(Err(()));
    }
    let spec = value.strip_prefix("bytes=")?;
    let spec = spec.split(',').next()?.trim();
    let (start, end) = spec.split_once('-')?;

    let (start, end) = if start.trim().is_empty() {
        // `bytes=-500` means the last 500 bytes.
        let suffix: u64 = end.trim().parse().ok()?;
        if suffix == 0 {
            return Some(Err(()));
        }
        let start = length.saturating_sub(suffix);
        (start, length - 1)
    } else {
        let start: u64 = start.trim().parse().ok()?;
        let end: u64 = if end.trim().is_empty() {
            length - 1
        } else {
            end.trim().parse().ok()?
        };
        (start, end)
    };

    if start >= length || start > end {
        return Some(Err(()));
    }
    Some(Ok((start, end.min(length - 1))))
}

fn unique_file_name(
    directory: &Path,
    scope: &str,
    id: &str,
    name: &str,
    index: &Mutex<Index>,
) -> String {
    let cleaned = sanitize_file_name(name, id);
    let candidate = directory.join(&cleaned);
    if !candidate.exists() {
        return cleaned;
    }

    let index = index.lock().expect("offline index lock");
    if index
        .songs
        .get(&index_key(scope, id))
        .is_some_and(|entry| entry.path == candidate)
    {
        return cleaned;
    }

    // The name belongs to a file Jesty does not own (often a real track in a
    // folder the user picked), so never overwrite it: always suffix the new copy.
    let suffix = &id[..id.len().min(8)];
    let path = Path::new(&cleaned);
    let stem = path
        .file_stem()
        .and_then(|value| value.to_str())
        .unwrap_or("track");
    let extension = path.extension().and_then(|value| value.to_str());
    match extension {
        Some(extension) => format!("{stem} - {suffix}.{extension}"),
        None => format!("{stem} - {suffix}"),
    }
}

fn sanitize_file_name(name: &str, id: &str) -> String {
    let base = name
        .rsplit(['/', '\\'])
        .next()
        .unwrap_or("")
        .trim_matches(|character: char| character == '.' || character == ' ');

    let mut cleaned: String = base
        .chars()
        .filter(|character| {
            !character.is_control() && !matches!(character, ':' | '*' | '?' | '"' | '<' | '>' | '|')
        })
        .take(120)
        .collect();
    cleaned = cleaned.trim().trim_matches('.').to_string();

    if cleaned.is_empty() || cleaned == ".." {
        return format!("{id}.bin");
    }

    // Windows treats these as device names even with an extension, so a track
    // literally called "CON" or "NUL" cannot be written there.
    let stem = cleaned
        .rsplit_once('.')
        .map(|(stem, _)| stem)
        .unwrap_or(&cleaned)
        .to_ascii_lowercase();
    let reserved = matches!(
        stem.as_str(),
        "con"
            | "prn"
            | "aux"
            | "nul"
            | "com1"
            | "com2"
            | "com3"
            | "com4"
            | "com5"
            | "com6"
            | "com7"
            | "com8"
            | "com9"
            | "lpt1"
            | "lpt2"
            | "lpt3"
            | "lpt4"
            | "lpt5"
            | "lpt6"
            | "lpt7"
            | "lpt8"
            | "lpt9"
    );
    if reserved {
        return format!("{id}-{cleaned}");
    }

    cleaned
}

fn unique_token() -> String {
    use std::sync::atomic::{AtomicU64, Ordering};

    static COUNTER: AtomicU64 = AtomicU64::new(0);
    let nanos = std::time::SystemTime::now()
        .duration_since(std::time::UNIX_EPOCH)
        .map(|elapsed| elapsed.as_nanos())
        .unwrap_or(0);
    format!("{nanos:x}{:x}", COUNTER.fetch_add(1, Ordering::Relaxed))
}

fn valid_id(id: &str) -> bool {
    !id.is_empty()
        && id.len() <= 64
        && id.chars().all(|character| {
            character.is_ascii_alphanumeric() || character == '-' || character == '_'
        })
}

fn index_key(scope: &str, id: &str) -> String {
    format!("{scope}:{id}")
}

/// Derives a stable per-account/per-server key for the desktop offline index.
/// Returns None when the request lacks the scope or carries an unreasonable one.
fn scope_from_request(raw_url: &str) -> Option<String> {
    let account = query_param(raw_url, "account")?;
    let server = query_param(raw_url, "server")?;
    if account.is_empty() || account.len() > 128 || server.is_empty() || server.len() > 512 {
        return None;
    }
    let mut first: u64 = 0xcbf29ce484222325;
    let mut second: u64 = 0x84222325cbf29ce4;
    for byte in account
        .bytes()
        .chain(std::iter::once(0))
        .chain(server.bytes())
    {
        first ^= u64::from(byte);
        first = first.wrapping_mul(0x100000001b3);
        second ^= u64::from(byte);
        second = second.wrapping_mul(0x100000001b3);
    }
    Some(format!("{first:016x}{second:016x}"))
}

pub(crate) fn query_param(raw_url: &str, key: &str) -> Option<String> {
    let query = raw_url.split_once('?')?.1;
    for pair in query.split('&') {
        let (name, value) = pair.split_once('=').unwrap_or((pair, ""));
        if name == key {
            return Some(percent_decode(value));
        }
    }
    None
}

fn percent_decode(input: &str) -> String {
    let bytes = input.as_bytes();
    let mut output = Vec::with_capacity(bytes.len());
    let mut index = 0;
    while index < bytes.len() {
        if bytes[index] == b'%' && index + 2 < bytes.len() {
            if let (Some(high), Some(low)) = (hex(bytes[index + 1]), hex(bytes[index + 2])) {
                output.push(high * 16 + low);
                index += 3;
                continue;
            }
        }
        if bytes[index] == b'+' {
            output.push(b' ');
        } else {
            output.push(bytes[index]);
        }
        index += 1;
    }
    String::from_utf8_lossy(&output).into_owned()
}

fn hex(byte: u8) -> Option<u8> {
    match byte {
        b'0'..=b'9' => Some(byte - b'0'),
        b'a'..=b'f' => Some(byte - b'a' + 10),
        b'A'..=b'F' => Some(byte - b'A' + 10),
        _ => None,
    }
}

fn read_json<T: for<'de> Deserialize<'de>>(path: &Path) -> Option<T> {
    let text = fs::read_to_string(path).ok()?;
    serde_json::from_str(&text).ok()
}

fn write_json<T: Serialize>(path: &Path, value: &T) -> io::Result<()> {
    if let Some(directory) = path.parent() {
        fs::create_dir_all(directory)?;
    }
    let temporary = path.with_extension("tmp");
    fs::write(&temporary, serde_json::to_vec_pretty(value)?)?;
    fs::rename(temporary, path)
}

fn header(name: &str, value: &str) -> Header {
    Header::from_bytes(name.as_bytes(), value.as_bytes()).unwrap_or_else(|_| {
        Header::from_bytes(&b"X-Jesty"[..], &b"1"[..]).expect("fallback header")
    })
}

fn json(status: u16, body: serde_json::Value) -> Response<std::io::Cursor<Vec<u8>>> {
    crate::json_response(status, body)
}

fn forbidden() -> ResponseBox {
    json(403, serde_json::json!({ "error": "forbidden" })).boxed()
}

const AUDIO_EXTENSIONS: [&str; 7] = ["mp3", "m4a", "aac", "flac", "wav", "ogg", "opus"];

fn allowed_audio_extension(extension: &str) -> bool {
    AUDIO_EXTENSIONS
        .iter()
        .any(|allowed| extension.eq_ignore_ascii_case(allowed))
}

fn has_allowed_audio_extension(name: &str) -> bool {
    Path::new(name)
        .extension()
        .and_then(|extension| extension.to_str())
        .is_some_and(allowed_audio_extension)
}

fn normalize_audio_extension(name: &str) -> String {
    match name.rsplit_once('.') {
        Some((stem, extension)) if !stem.is_empty() => {
            format!("{stem}.{}", extension.to_ascii_lowercase())
        }
        _ => name.to_string(),
    }
}

fn extension_for_content_type(value: &str) -> Option<&'static str> {
    let mime = value
        .split(';')
        .next()
        .unwrap_or("")
        .trim()
        .to_ascii_lowercase();
    match mime.as_str() {
        "audio/mpeg" | "audio/mp3" => Some("mp3"),
        "audio/mp4" | "audio/m4a" | "audio/x-m4a" => Some("m4a"),
        "audio/aac" | "audio/x-aac" => Some("aac"),
        "audio/flac" | "audio/x-flac" => Some("flac"),
        "audio/wav" | "audio/x-wav" | "audio/wave" => Some("wav"),
        "audio/ogg" | "audio/vorbis" => Some("ogg"),
        "audio/opus" => Some("opus"),
        _ => None,
    }
}

/// Sanitizes the upload name and guarantees an allowed audio extension. When the
/// UI sends a generic extension (for example `.audio`), the request's audio
/// Content-Type picks a safe extension; anything else is rejected.
fn audio_file_name(name: &str, id: &str, content_type: Option<&str>) -> Option<String> {
    let cleaned = sanitize_file_name(name, id);
    if has_allowed_audio_extension(&cleaned) {
        return Some(normalize_audio_extension(&cleaned));
    }

    let extension = content_type.and_then(extension_for_content_type)?;
    let path = Path::new(&cleaned);
    let stem = path
        .file_stem()
        .and_then(|value| value.to_str())
        .map(str::trim)
        .filter(|value| !value.is_empty() && *value != "..")
        .unwrap_or(id);
    let candidate = sanitize_file_name(&format!("{stem}.{extension}"), id);
    has_allowed_audio_extension(&candidate).then_some(candidate)
}

/// Ensures a user-chosen download folder is an existing or creatable directory
/// strictly inside the home directory. Symlinks that leave home and paths with
/// parent components are rejected before anything is created.
fn validate_download_dir(candidate: &Path, home: &Path) -> Result<PathBuf, String> {
    if !candidate.is_absolute() {
        return Err("Choose an absolute folder path.".to_string());
    }
    if candidate
        .components()
        .any(|component| matches!(component, Component::ParentDir))
    {
        return Err("The folder path must not contain '..'.".to_string());
    }

    let home = fs::canonicalize(home)
        .map_err(|error| format!("Could not read the home directory: {error}"))?;

    let mut probe = candidate;
    let mut tail: Vec<OsString> = Vec::new();
    while !probe.exists() {
        let Some(name) = probe.file_name() else {
            return Err("Choose a folder inside your home directory.".to_string());
        };
        tail.push(name.to_os_string());
        let Some(parent) = probe.parent() else {
            return Err("Choose a folder inside your home directory.".to_string());
        };
        probe = parent;
    }

    let mut resolved =
        fs::canonicalize(probe).map_err(|error| format!("That folder cannot be read: {error}"))?;
    if !resolved.starts_with(&home) {
        return Err("Choose a folder inside your home directory.".to_string());
    }

    for name in tail.iter().rev() {
        resolved.push(name);
        if let Ok(metadata) = fs::symlink_metadata(&resolved) {
            if metadata.file_type().is_symlink() {
                return Err("The folder must not use symbolic links.".to_string());
            }
        }
    }

    fs::create_dir_all(&resolved)
        .map_err(|error| format!("Could not create the folder: {error}"))?;
    let canonical = fs::canonicalize(&resolved)
        .map_err(|error| format!("Could not check the folder: {error}"))?;
    if canonical == home || !canonical.starts_with(&home) {
        return Err("Choose a folder inside your home directory.".to_string());
    }
    let metadata =
        fs::metadata(&canonical).map_err(|error| format!("Could not check the folder: {error}"))?;
    if !metadata.is_dir() {
        return Err("Choose a folder, not a file.".to_string());
    }
    Ok(canonical)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn parses_byte_ranges() {
        assert_eq!(parse_range("bytes=0-99", 1000), Some(Ok((0, 99))));
        assert_eq!(parse_range("bytes=900-", 1000), Some(Ok((900, 999))));
        assert_eq!(parse_range("bytes=-100", 1000), Some(Ok((900, 999))));
        assert_eq!(parse_range("bytes=900-5000", 1000), Some(Ok((900, 999))));
        assert_eq!(parse_range("bytes=1000-", 1000), Some(Err(())));
        assert_eq!(parse_range("bytes=10-5", 1000), Some(Err(())));
        assert_eq!(parse_range("seconds=0-1", 1000), None);
        assert_eq!(parse_range("bytes=-0", 1000), Some(Err(())));
    }

    #[test]
    fn keeps_file_names_inside_the_download_folder() {
        assert_eq!(sanitize_file_name("../../evil.mp3", "song"), "evil.mp3");
        assert_eq!(
            sanitize_file_name("Artist - Title.mp3", "song"),
            "Artist - Title.mp3"
        );
        assert_eq!(sanitize_file_name("a:b?.mp3", "song"), "ab.mp3");
        assert_eq!(sanitize_file_name("..", "song"), "song.bin");
        assert_eq!(sanitize_file_name("", "song"), "song.bin");
    }

    #[test]
    fn rejects_ids_that_could_escape_a_path() {
        assert!(valid_id("c0a80101-0000-0000-0000-000000000000"));
        assert!(!valid_id("../song"));
        assert!(!valid_id("song/other"));
        assert!(!valid_id(""));
    }

    #[test]
    fn offline_index_is_scoped_per_account_and_server() {
        let a =
            scope_from_request("/__offline/songs/x?account=user-a&server=https%3A%2F%2Fa.example");
        let b =
            scope_from_request("/__offline/songs/x?account=user-b&server=https%3A%2F%2Fa.example");
        let c =
            scope_from_request("/__offline/songs/x?account=user-a&server=https%3A%2F%2Fb.example");
        assert!(a.is_some());
        assert_ne!(a, b);
        assert_ne!(a, c);
        assert_eq!(
            a,
            scope_from_request("/__offline/songs/y?server=https%3A%2F%2Fa.example&account=user-a")
        );
        assert!(scope_from_request("/__offline/songs/x").is_none());
        assert!(scope_from_request("/__offline/songs/x?account=&server=s").is_none());
        assert_ne!(index_key("a", "song"), index_key("b", "song"));
    }

    #[test]
    fn reads_the_offline_token_from_the_query_string() {
        let raw = "/__offline/songs/abc?jesty_offline_token=deadbeef&name=Song.mp3";
        assert_eq!(
            query_param(raw, crate::OFFLINE_TOKEN_QUERY_PARAM).as_deref(),
            Some("deadbeef")
        );
        assert_eq!(query_param(raw, "name").as_deref(), Some("Song.mp3"));
        assert_eq!(query_param(raw, "missing"), None);
    }

    #[test]
    fn allows_only_audio_uploads() {
        assert_eq!(
            audio_file_name("Artist - Title.mp3", "song", None).as_deref(),
            Some("Artist - Title.mp3")
        );
        assert_eq!(
            audio_file_name("Track.MP3", "song", None).as_deref(),
            Some("Track.mp3")
        );
        assert_eq!(
            audio_file_name("../../evil.flac", "song", None).as_deref(),
            Some("evil.flac")
        );
        assert!(has_allowed_audio_extension("x.opus"));
        assert!(!has_allowed_audio_extension("x.exe"));
        for name in ["evil.sh", "evil.plist", "evil.bat", "evil", "evil.mp3.sh"] {
            assert_eq!(audio_file_name(name, "song", None), None, "{name}");
            assert_eq!(
                audio_file_name(name, "song", Some("application/octet-stream")),
                None,
                "{name}"
            );
        }
        // The web UI falls back to a generic `.audio` extension when the song
        // has no format; map it from the request's audio MIME type.
        assert_eq!(
            audio_file_name("Song [12345678].audio", "song", Some("audio/mpeg")).as_deref(),
            Some("Song [12345678].mp3")
        );
        assert_eq!(
            audio_file_name("track", "song", Some("audio/flac; codecs=flac")).as_deref(),
            Some("track.flac")
        );
        assert_eq!(
            audio_file_name("evil.sh", "song", Some("audio/ogg")).as_deref(),
            Some("evil.ogg")
        );
    }

    #[test]
    fn restricts_download_folders_to_home() {
        let root = std::env::temp_dir().join(format!("jesty-offline-test-{}", unique_token()));
        let home = root.join("home");
        let inside = home.join("Music");
        let outside = root.join("outside");
        fs::create_dir_all(&home).expect("temp home");

        let resolved = validate_download_dir(&inside, &home).expect("inside home allowed");
        assert!(resolved.ends_with("Music"));
        assert!(resolved.is_dir());
        assert!(validate_download_dir(&home, &home).is_err());
        assert!(validate_download_dir(Path::new("Music"), &home).is_err());
        assert!(validate_download_dir(&home.join("..").join("outside"), &home).is_err());
        assert!(validate_download_dir(&outside, &home).is_err());
        assert!(!outside.exists());

        #[cfg(unix)]
        {
            use std::os::unix::fs::symlink;
            fs::create_dir_all(&outside).expect("outside dir");
            let link = home.join("escape");
            symlink(&outside, &link).expect("symlink");
            assert!(validate_download_dir(&link.join("nested"), &home).is_err());
            assert!(!outside.join("nested").exists());
        }

        let _ = fs::remove_dir_all(&root);
    }
}
