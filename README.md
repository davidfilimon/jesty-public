<p align="center">
  <img src="jesty-ui/public/favicon.svg" width="104" alt="Jesty logo">
</p>

<h1 align="center">Jesty</h1>

<p align="center">
  <strong>Your music, on your server.</strong><br>
  A self-hosted music server with a recommendation engine and native clients for the web, desktop, iPhone and Android.
</p>

<p align="center">
  <a href="https://github.com/davidfilimon/jesty-public/actions/workflows/ci.yml"><img src="https://github.com/davidfilimon/jesty-public/actions/workflows/ci.yml/badge.svg" alt="CI"></a>
  <a href="https://github.com/davidfilimon/jesty-public/actions/workflows/docker.yml"><img src="https://github.com/davidfilimon/jesty-public/actions/workflows/docker.yml/badge.svg" alt="Docker image"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-AGPL--3.0-blue" alt="License: AGPL-3.0"></a>
  <img src="https://img.shields.io/badge/.NET-10-512BD4" alt=".NET 10">
  <img src="https://img.shields.io/badge/Docker-ghcr.io-2496ED" alt="Docker">
</p>

Jesty indexes the music folder on hardware you own and streams it to every device
you use. It keeps accounts, playlists, ratings, play history and artwork in its
own PostgreSQL and MongoDB, recommends what to play next from your own listening
habits and the sound of each track, and ships with a browser UI, a Tauri desktop
app, an iOS app and an Android app.

## Screenshots

| Home — recommendations with a reason | Shared playlist & now playing |
| --- | --- |
| ![Jesty home screen with personalized shelves and the reason under every suggestion](docs/images/home.jpg) | ![A playlist with its members and the now-playing bar](docs/images/playlist.jpg) |
| **Now playing, lyrics and the reorderable queue** | **Listening now** |
| ![The now-playing view with synced lyrics and a reorderable queue](docs/images/music-queue.jpg) | ![Library with the listening-now panel showing another listener](docs/images/listening-now.jpg) |

## Quick start — Docker all-in-one

One command starts the API, the Web UI, PostgreSQL and MongoDB. No Node, .NET or
database installation is needed on the host.

```bash
curl -fsSL https://raw.githubusercontent.com/davidfilimon/jesty-public/main/scripts/docker-setup.sh | sh
```

The setup script uses the current directory when you are already in a Jesty
checkout; otherwise it creates `./jesty`, downloads `docker-compose.yml`, creates
`music/`, generates `.env` (mode 600) with random `POSTGRES_PASSWORD`,
`JWT_SIGNING_KEY` and `WATCHTOWER_TOKEN` values without overwriting an existing
`.env`, then runs `docker compose pull && docker compose up -d` and prints the
URL (default **http://localhost:5080**). Add your audio files to `music/` and
reload the page.

Or do the same steps manually:

```bash
git clone https://github.com/davidfilimon/jesty-public.git
cd jesty-public
mkdir -p music
cp /path/to/your/music/* music/
docker compose up -d
```

Open **http://localhost:5080** and create the first account (it becomes the
administrator). The same page serves the admin panel at `/admin/`.

- The image is published to **`ghcr.io/davidfilimon/jesty-public`**: `latest`
  follows stable `v*` releases and `main` follows the main branch. `docker compose up -d`
  pulls `latest`, or builds it locally with `docker compose up -d --build` if it is not
  available yet.
- Music lives in `./music` on the host, mounted at `/music` in the container.
- Useful environment variables (put them in a `.env` next to `docker-compose.yml`):

  | Variable | Default | Purpose |
  | --- | --- | --- |
  | `JESTY_BIND` | `0.0.0.0` | Host bind address — set to `127.0.0.1` behind a host reverse proxy (Caddy/Nginx) |
  | `JESTY_PORT` | `5080` | Host port for the UI and API |
  | `JESTY_TRUSTED_PROXY` | *(empty)* | Reverse-proxy / Docker gateway IP (e.g. `172.18.0.1`) trusted for `X-Forwarded-For` rate limiting |
  | `POSTGRES_PASSWORD` | `jesty` | Database password — change it for a real deployment |
  | `JWT_SIGNING_KEY` | generated and stored in `/data` | Keeps sessions valid across restarts |
  | `JESTY_ALLOW_REMOTE_FIRST_ADMIN` | `true` | Allows the first admin to be created from `http://localhost:5080` through Docker's bridge; set to `false` on an untrusted network before creating the first account |
  | `WATCHTOWER_TOKEN` | `jesty-local-watchtower` | Shared token for the internal Watchtower updater; change it in `.env` on a shared host |

- Docker installs update themselves: the image records its version/commit and the
  **Server update** card in Profile checks GitHub for a newer published image.
  Clicking update asks the internal Watchtower service to pull the image and
  recreate only the app container (data volumes and music are kept). Docker's
  socket is mounted only into Watchtower, never into the app container.
- Data persists in `jesty-postgres-data`, `jesty-mongo-data` and `jesty-app-data`.
  Backups and restore: see [`jesty-server/README.md`](jesty-server/README.md).

Prefer a Raspberry Pi or a native service with HTTPS? The one-shot installer,
systemd unit, Tailscale/Cloudflare tunnel and backup scripts are documented in
[`jesty-server/README.md`](jesty-server/README.md).

## What it does

- **Library & streaming** — scans a folder, edits metadata, serves range streams
  through short-lived, song-scoped playback tickets.
- **Playlists & collections** — personal and shared playlists with members,
  visibility and covers, liked songs, 1–5 star ratings and computed smart
  playlists (Recently added, Recently played, On repeat, Forgotten favourites,
  Top rated, Never played).
- **Recommendations** — a self-explaining hybrid recommender with reasons,
  content-aware cold start, Home filters, mood controls, recommendation feedback,
  artist blocking, and a radio that continues after a queue ends.
- **Radio** — search and stream stations from the free Radio Browser directory.
- **Listening log & insights** — every play records context, completion and
  listened seconds; used by the recommender and the Year in Review recap.
- **Social** — presence and who-is-listening-now, same-account device transfer,
  private messaging with song/artist/album/playlist cards, listening parties
  with one shared queue, and server-to-server sync with pairing codes.
- **Audio** — offline loudness analysis (EBU R128-style LUFS) for ReplayGain-style
  normalisation, tempo/mood/timbre features for recommendations, synced lyrics,
  ListenBrainz scrobbling.
- **Admin** — stats, live logs, console, invites, server updates, tunnel setup.

## Clients

| Client | Stack | Highlights |
| --- | --- | --- |
| **Web UI** | React 19, TypeScript, Vite | Served directly by the server in Docker; responsive phone layout; full library, Home, playlists, radio, parties, messages, profile |
| **Desktop** | Tauri 2 (macOS, Windows, Linux) | Native window, tray, in-app auto-update via `latest.json`; see [`jesty-desktop/README.md`](jesty-desktop/README.md) |
| **iOS** | SwiftUI (iOS 17+) | Background audio, lock-screen controls, AirPlay route picker, CarPlay library/playlists, offline downloads, queue persistence, synced lyrics; see [`jesty-ios/README.md`](jesty-ios/README.md) |
| **Android** | Kotlin + Jetpack Compose | iOS-parity flows: Home filters/album shelf, artist/album/similar pages, playlist members, cover upload and M3U/PLS/CSV/JSON import/export, library sort/liked/account search, Friends/Messages, listening parties, shared playlists, offline sync and queued plays, synced lyrics, QR pairing, admin library tools, radio, Year in Review, in-app APK updates; see [`jesty-android/README.md`](jesty-android/README.md) |

The macOS and Windows desktop installers are unsigned unless signing secrets are configured:
on macOS open the app once with right-click → Open (Gatekeeper), and on Windows choose
More info → Run anyway (SmartScreen).

### Updates

| Platform | How updates work |
| --- | --- |
| Desktop | 100% in-app — `latest.json` + Tauri updater |
| Android | In-app updater in Profile → Updates (downloads the GitHub release APK, one system confirmation tap) or [Obtainium](https://github.com/ImranR98/Obtainium) against GitHub Releases |
| iOS (no App Store) | Add the AltStore / SideStore source once: `https://github.com/davidfilimon/jesty-public/releases/latest/download/altstore-source.json` |
| iOS (App Store / TestFlight) | With a paid Apple Developer account |

The app also checks GitHub Releases and shows a small update banner in iOS and
Android.

## Architecture at a glance

```mermaid
flowchart LR
    Web["Web / Desktop"] --> API
    iOS["iOS"] --> API
    Android["Android"] --> API
    API["Jesty server (ASP.NET Core)"]
    API --> DB[("PostgreSQL")]
    API --> Logs[("MongoDB")]
    API --> Files["Music folder"]
    API --> Rec["Recommender + listening log"]
```

- **Server**: ASP.NET Core minimal APIs on .NET 10, EF Core + PostgreSQL, MongoDB
  for request logs, FFmpeg + Python/NumPy for offline audio analysis.
- **Clients**: one React UI shared by the browser and the Tauri desktop shell,
  plus native SwiftUI and Compose apps talking to the same REST API.
- **Self-contained**: no cloud catalogue, no telemetry, no DRM; audio stays on
  your disk.

## Documentation

| Document | Contents |
| --- | --- |
| [`docs/SRS.md`](docs/SRS.md) | Software Requirements Specification (requirements, interfaces, verification) |
| [`SECURITY.md`](SECURITY.md) | How to report a vulnerability privately |
| [`PRIVACY.md`](PRIVACY.md) | Data handling, local storage and external requests |
| [`jesty-server/README.md`](jesty-server/README.md) | Installer, Docker dev services, HTTPS/tunnels, API reference, backups, admin panel |
| [`jesty-desktop/README.md`](jesty-desktop/README.md) | Desktop build, tray and update channel |
| [`jesty-ios/README.md`](jesty-ios/README.md) | XcodeGen project, simulator/device build, AirPlay/CarPlay, SideStore source |
| [`jesty-android/README.md`](jesty-android/README.md) | Gradle/Compose build, signing, in-app updates |
| [`tools/evaluate/README.md`](tools/evaluate/README.md) | Offline/online recommender evaluation |

## Development

```bash
# API + dev databases
docker compose -f jesty-server/docker-compose.yml up -d --wait db mongo
dotnet run --project jesty-server/Jesty.Music.Api.csproj --urls http://127.0.0.1:5080

# Web UI (Vite dev server with proxy to the API)
cd jesty-ui && npm ci && npm run dev

# Server, UI, Python and Android tests
dotnet test jesty-server/tests/Jesty.Local.Tests/Jesty.Local.Tests.csproj --nologo
cd jesty-ui && npm test && npx tsc -b && npm run build
cd jesty-server && python3 -m unittest tests.test_analyze_audio
cd tools/evaluate && python3 -m unittest discover -s tests -t .
cd jesty-android && ./gradlew assembleDebug

# iOS project from project.yml
cd jesty-ios && xcodegen generate && open Jesty.xcodeproj
```

Requirements: .NET 10 SDK, Node 24+, Docker Compose, Python 3 with `numpy` and
FFmpeg for audio analysis, Xcode 16+ for iOS, JDK 17 + Android SDK 35 for Android.

## License

GNU Affero General Public License v3.0 (AGPL-3.0) — see [`LICENSE`](LICENSE).
Copyright (C) 2026 Filimon David.

Jesty is free and open-source software: you can use, study, modify and redistribute it
under the terms of the GNU AGPLv3. Anyone who runs a modified version as a network
service must make the corresponding source code available under the same license.

