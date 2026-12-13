# Jesty Desktop

A small Tauri v2 shell that runs the existing Jesty web UI in a native window.
It does **not** bundle the server, PostgreSQL, Python or FFmpeg; it
connects to a running Jesty server.

## Requirements

- Node.js 22+ and npm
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

`.github/workflows/desktop-release.yml` builds macOS (Apple Silicon and Intel),
Windows and Linux from one tag and publishes the installers plus the updater
manifest (`latest.json`) to a **public releases repository**, so people can
download installers without access to the source.

One-time setup:

1. Create a public repository with a `main` branch, e.g.
   `davidfilimon/jesty-releases`. It only holds binaries and `latest.json`.
2. Create a fine-grained personal access token with *Contents: Read and write*
   on that repository and save it as the secret `RELEASES_TOKEN`.
3. Optional repository variables if the repository is named differently:
   `RELEASES_OWNER`, `RELEASES_REPO`. Keep `RELEASES_REPO` in sync with the
   updater endpoint in `tauri.conf.json`.
4. Add the updater key as `TAURI_SIGNING_PRIVATE_KEY` (contents of
   `~/.tauri/jesty.key`; the key has no password).
5. Push a tag:

   ```sh
   git tag desktop-v0.1.17
   git push origin desktop-v0.1.17
   ```

The workflow reads the version from the tag, builds the UI and the app for each
platform, signs the updater bundles and publishes the release with `latest.json`
that contains one entry per platform, so the in-app update works everywhere.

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
  "Windows protected your PC" prompt (More info → Run anyway). There is no free
  option for a private app; SignPath's free program only covers open source.
- **Linux** — no signing; users need `libwebkit2gtk-4.1` (bundled by most
  desktops) for the AppImage/deb to run.

The public key in `tauri.conf.json` must match the private key used for signing.
If the key is ever regenerated, update both the config and the secret.

## How it works

- Closing the window does not quit: it hides Jesty to the system tray and keeps
  the webview (and playback) alive. The tray menu has **Show Jesty** and **Quit
  Jesty**; only Quit exits the process. A second launch is caught by
  `tauri-plugin-single-instance` and just re-shows the running window, so it never
  starts a second copy on a different loopback origin.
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
  permissions. Development builds (`tauri dev`) have neither endpoint and the
  button stays hidden.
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
