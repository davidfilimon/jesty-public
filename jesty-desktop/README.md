# Jesty Desktop

A small Tauri v2 shell that runs the existing Jesty web UI in a native window.
It does **not** bundle the server, PostgreSQL, Python or FFmpeg; it
connects to a running Jesty server.

## Requirements

- Node.js 24+ and npm
- Rust (stable) and Cargo
- macOS: Xcode Command Line Tools

Install the JavaScript dependencies once. The desktop build bundles the UI, so
its dependencies are needed too:

```sh
cd jesty-desktop
npm install
npm --prefix ../jesty-ui ci
```

## Run in development

```sh
npm run dev
```

This builds the current UI, copies it into the app, starts the Vite dev server
and opens the native window. The API server defaults to
`http://127.0.0.1:5080`; change it from the sign-in screen if needed.

## Build the app

The updater artifacts must be signed, so pass the private key generated with
`npx tauri signer generate` (this repo's key lives at `~/.tauri/jesty.key`):

```sh
TAURI_SIGNING_PRIVATE_KEY=/Users/<you>/.tauri/jesty.key npm run build
```

The `.app` / `.dmg`, plus the updater's `.app.tar.gz` and `.sig`, end up in
`src-tauri/target/release/bundle/`. On Windows the bundles are `.msi` and
`-setup.exe` (NSIS); on Linux `.deb` and `.AppImage`.

`npm run build:app` compiles the binary without creating installers.

## Releasing every platform

`.github/workflows/release.yml` builds every platform (server, web, desktop,
Android and iOS) from one tag. The desktop job builds macOS (Apple Silicon and
Intel), Windows and Linux and publishes the installers plus the updater manifest
(`latest.json`) to the GitHub release in this repository. The in-app updater
reads
`https://github.com/davidfilimon/jesty-public/releases/latest/download/latest.json`,
so a new `v*` tag updates existing desktop installs.

One-time setup:

1. Add the updater key as the secret `TAURI_SIGNING_PRIVATE_KEY` (contents of
   `~/.tauri/jesty.key`; the key has no password). Without it the installers are
   still built, but without updater signatures and without `latest.json`.
2. Push a tag:

   ```sh
   git tag v1.0.0
   git push origin v1.0.0
   ```

The workflow reads the version from the tag, builds the UI and the app for each
platform, signs the updater bundles and writes `latest.json` once from the
release assets (one entry per platform), so the in-app update works everywhere.
The same tag also builds the server, web bundle, Android APK and iOS builds.

## Code signing

The app runs unsigned, but other machines complain about it. Signing needs
certificates you own; the workflow picks them up from secrets and skips signing
when they are missing:

- **macOS** — an Apple Developer ID Application certificate plus notarization
  credentials: `APPLE_CERTIFICATE` (base64 `.p12`), `APPLE_CERTIFICATE_PASSWORD`,
  `APPLE_SIGNING_IDENTITY`, `APPLE_ID`, `APPLE_PASSWORD` (app-specific password)
  and `APPLE_TEAM_ID`. Without them macOS shows "unidentified developer" and the
  app has to be opened with right-click → Open once.
- **Windows** — `SmartScreen` only trusts a real code signing certificate.
  `scripts/sign-windows.ps1` supports both common CI options. Set the repository
  variable `ENABLE_WINDOWS_SIGNING=true` as well; the workflow skips both Windows
  signing steps while it is unset.
  - Azure Trusted Signing (no hardware token, ~10 USD/month, needs an Azure
    subscription and identity validation): `AZURE_TENANT_ID`, `AZURE_CLIENT_ID`,
    `AZURE_CLIENT_SECRET`, `AZURE_CODE_SIGNING_ENDPOINT`,
    `AZURE_CODE_SIGNING_ACCOUNT`, `AZURE_CERTIFICATE_PROFILE`
  - a PFX certificate: `WINDOWS_CERT_PFX_BASE64` (base64 of the `.pfx`) and
    `WINDOWS_CERT_PASSWORD`

  Without either, Windows builds are produced unsigned and show the
  "Windows protected your PC" prompt (More info → Run anyway). SignPath's free
  program for open-source projects is an option now that Jesty is AGPL-3.0.
- **Linux** — no signing; users need `libwebkit2gtk-4.1` (bundled by most
  desktops) for the AppImage/deb to run.

The public key in `tauri.conf.json` must match the private key used for signing.
If the key is ever regenerated, update both the config and the secret.

## How it works

- Closing the window does not quit: it hides Jesty to the system tray and keeps
  the webview (and playback) alive. The tray menu has **Show Jesty**, **Show /
  hide overlay HUD** and **Quit Jesty**; only Quit exits the process. A second
  launch is caught by `tauri-plugin-single-instance` and just re-shows the running
  window, so it never starts a second copy on a different loopback origin.
- In release builds the UI is embedded in the binary and served from a tiny
  loopback HTTP server (`http://127.0.0.1:43117`, fixed so the webview keeps its
  selected server, theme and saved sessions between launches).
- Because that loopback origin counts as *remote* in Tauri, the window commands
  used by the drag regions (`start_dragging`, `internal_toggle_maximize`) are
  granted by `capabilities/remote-drag.json` for `http://127.0.0.1:*`. Without
  it, dragging works in `tauri dev` (the dev URL is a local origin) but not in
  the packaged app.
- The first launch points the UI at `http://127.0.0.1:5080`. Any other server can
  be selected on the sign-in screen, including a remote one on the LAN.
- Release builds expose `/__update/check` and `/__update/install` on the same
  loopback origin, so the UI can offer updates without needing Tauri IPC
  permissions. The bridge also starts during `tauri dev` and Vite proxies the
  `/__*` routes to it, so the same desktop features work in development.
- An always-on-top overlay window (`?overlay=1`) floats over other apps. In its
  passive state it is a compact click-through card (cover, title, artist,
  progress, app logo) that ignores cursor events so it does not interrupt games
  or steal focus. Its position snaps per edge after leaving interactive mode:
  it sticks to whichever screen edges it is near (bottom edge without jumping
  to a corner, or a corner when it touches both or was dragged off-screen) and
  remembers that dock in `overlay-anchor.json` in the app config directory.
  The **Show / hide overlay** keybind (`Alt+Shift+J` on Windows/Linux,
  `Option+Shift+J` on macOS by default, configurable in Profile → Keybinds)
  toggles interactive mode: the card expands into the full player surface
  (transport, seek, volume popover, like, queue with search and tuners, synced
  lyrics, listening parties, Radio DJ) sized to fit inside the screen from the
  docked edges, with panels opening upward when there is no room below. `Esc`,
  the lock button or losing focus returns it to the click-through card.
  Playback state is synced with the main window over a same-origin
  `BroadcastChannel`. On Windows the window is non-activating so clicking its
  controls does not alt-tab a game; text fields (queue search, party code)
  temporarily enable keyboard focus while typing.
- Playback shortcuts are registered as native global shortcuts through
  `tauri-plugin-global-shortcut`, so they work while Jesty is in the background
  or hidden in the tray. Single keys and modifier combinations (`Cmd/Ctrl`,
  `Alt`, `Shift` + key) are supported on every desktop platform. Profile →
  Keybinds saves them in local storage and POSTs them to the shell over the
  token-protected `/__keybinds/*` bridge; recording a new key temporarily
  unregisters them so the key reaches the settings card. While recording, the
  media buttons (play/pause, next, previous) are also captured, including on
  macOS where they arrive as playback commands instead of keydown events; the
  system media keys keep working through Now Playing. On Linux global shortcuts
  use X11/XWayland; on macOS function keys may need Fn or different bindings if
  the system reserves them for media.
- Discord Rich Presence talks only to the local Discord desktop client over its
  IPC socket when **Show what I'm listening to on Discord** is enabled in
  Profile → Playback. It publishes a Listening activity with the track title,
  artist, album, playback timestamps and, when a public image is available, the
  album cover (a signed public cover URL when the server has a tunnel, otherwise
  the Deezer CDN artwork); it does not use Discord OAuth. On
  Linux/macOS the socket is looked up in `XDG_RUNTIME_DIR`, `TMPDIR`, `TMP`,
  `TEMP` and `/tmp` (including Flatpak and Snap paths), and on Windows in
  `\\.\pipe\discord-ipc-*`.
- On Windows the taskbar thumbnail toolbar also shows the current track's title
  and artist as the window title/tooltip above the previous/play/next buttons.
- On macOS the shell also registers the `nextTrack` and `previousTrack` media
  commands through `MPRemoteCommandCenter`, because WKWebView never exposes them
  to the system (the notch shows only pause otherwise). A click is forwarded to
  the UI as `window.__jestyMediaEvent('next'|'previous')`. Title, artwork and
  play/pause keep coming from the webview Media Session, so the now-playing panel
  looks exactly as before, just with the two track buttons added. Other platforms
  keep using the Media Session API alone.
- The window disables Tauri's internal drag-drop handler
  (`.disable_drag_drop_handler()`). That handler reports every drag as handled to
  generate `DragDropEvent`s, which stops HTML5 drag and drop inside the page; the
  UI owns drag and drop itself (queue reordering and the file drop zone), so the
  webview must handle it.
- The server's CORS policy allows loopback origins and Tauri origins, so the
  desktop client works without extra server configuration once the server is
  updated.

To refresh the embedded UI manually:

```sh
npm run build:ui
```

## Checks

```sh
cargo check --manifest-path src-tauri/Cargo.toml
```
