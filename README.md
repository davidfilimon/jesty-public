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
git clone https://github.com/davidfilimon/jesty-public.git
cd jesty-public
mkdir -p music
cp /path/to/your/music/* music/
docker compose up -d
```

Open **http://localhost:5080** and create the first account (it becomes the
administrator). The same page serves the admin panel at `/admin/`.

- The image is published to **`ghcr.io/davidfilimon/jesty-public`** on every
  `main` push and `v*` tag. `docker compose up -d` pulls it, or builds it locally
  with `docker compose up -d --build` if it is not available yet.
- Music lives in `./music` on the host, mounted at `/music` in the container.
- Useful environment variables (put them in a `.env` next to `docker-compose.yml`):

  | Variable | Default | Purpose |
  | --- | --- | --- |
  | `JESTY_PORT` | `5080` | Host port for the UI and API |
  | `POSTGRES_PASSWORD` | `jesty` | Database password — change it for a real deployment |
  | `JWT_SIGNING_KEY` | generated and stored in `/data` | Keeps sessions valid across restarts |
  | `JESTY_ALLOW_REMOTE_FIRST_ADMIN` | `true` | Allows the first admin to be created from `http://localhost:5080` through Docker's bridge; set to `false` on an untrusted network before creating the first account |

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
  Content-aware cold start, Home filters, mood controls, recommendation feedback,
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
| **Android** | Kotlin + Jetpack Compose | Same dark theme and core flows, Media3 `MediaSessionService` (background audio, lock-screen/Bluetooth controls), radio, Year in Review, in-app APK updates; see [`jesty-android/README.md`](jesty-android/README.md) |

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

## Software Requirements Specification

The complete SRS is also available as a standalone document at [`docs/SRS.md`](docs/SRS.md). The full text is included here so it is visible on the first page as well.

# Software Requirements Specification
## For Jesty

Version 1.0  
Prepared by Filimon David  
Personal project / dissertation  
2026-12-07

## Table of Contents
<!-- TOC -->
* [1. Introduction](#1-introduction)
    * [1.1 Document Purpose](#11-document-purpose)
    * [1.2 Product Scope](#12-product-scope)
    * [1.3 Definitions, Acronyms, and Abbreviations](#13-definitions-acronyms-and-abbreviations)
    * [1.4 References](#14-references)
    * [1.5 Document Overview](#15-document-overview)
* [2. Product Overview](#2-product-overview)
    * [2.1 Product Perspective](#21-product-perspective)
    * [2.2 Product Functions](#22-product-functions)
    * [2.3 Product Constraints](#23-product-constraints)
    * [2.4 User Characteristics](#24-user-characteristics)
    * [2.5 Assumptions and Dependencies](#25-assumptions-and-dependencies)
    * [2.6 Apportioning of Requirements](#26-apportioning-of-requirements)
* [3. Requirements](#3-requirements)
    * [3.1 External Interfaces](#31-external-interfaces)
    * [3.2 Functions](#32-functions)
    * [3.3 Quality of Service](#33-quality-of-service)
    * [3.4 Compliance](#34-compliance)
    * [3.5 Design and Implementation](#35-design-and-implementation)
    * [3.6 AI/ML](#36-aiml)
* [4. Verification](#4-verification)
* [5. Appendixes](#5-appendixes)
<!-- TOC -->

## Revision History

| Name | Date | Reason For Changes | Version |
|------|------|--------------------|---------|
| Filimon David | 2026-12-07 | Initial SRS derived from the project README | 1.0 |
| Filimon David | 2026-12-13 | Document messaging, sync, blocking, API additions and optional signing | 1.1 |

## 1. Introduction

### 1.1 Document Purpose
This document specifies the requirements for Jesty, a self-hosted music server with
native clients. It is the requirements source of truth for the author, the dissertation
committee and anyone operating or extending the system; installation and API details are
kept in the per-component READMEs referenced below. Every requirement is written so it can
be verified by the evidence listed in Section 4.

### 1.2 Product Scope
Jesty keeps a personal music library on hardware the operator owns and serves it to a
browser, a desktop app and an iPhone. The server indexes a folder, stores users, playlists,
play history, artwork and lyrics in its own PostgreSQL and MongoDB, and exposes them through
a REST API. Its recommendation engine — part of a dissertation on recommendation for
personal libraries — is evaluated offline on a public benchmark and online on the server's
own listening log.

In scope: library management, streaming, playlists, accounts and invitations, presence,
radio, the recommender, the listening log, direct messaging, server-to-server sync,
listening parties, artist-level recommendation blocking, administration, and the web,
desktop and iOS clients. Out of scope: a cloud catalogue, third-party accounts, telemetry,
DRM, music acquisition and paid distribution.

### 1.3 Definitions, Acronyms, and Abbreviations

| Term | Definition |
|------|------------|
| Affinity | The weighted profile built from a listener's likes, playlist entries and plays; drives ranking. |
| Caller / listener | An authenticated user of the server with the `User` role. |
| Admin / operator | A user with the `Admin` role who owns the deployment and its music folder. |
| Play event | One row in `play_events`: a play with its context, session, outcome and listened seconds. |
| Presence | A short-lived heartbeat that tells the server which client is playing what right now. |
| Playback ticket | A short-lived, per-track URL that a client exchanges for the audio stream. |
| Shelf | A ranked list on Home (recommendations, albums, recently played) with a display reason. |
| Session | Plays grouped by client session id, or by a 30-minute inactivity gap for older rows. |
| Snapshot | A frozen export of the evaluation tables, used to reproduce online numbers. |

### 1.4 References

| Document | Owner | Version | Date | Location | Type |
|----------|-------|---------|------|----------|------|
| IEEE 830 recommended practice for software requirements specifications | IEEE | 1998 | 1998 | — | Normative basis |
| ISO/IEC/IEEE 29148 systems and software engineering — life cycle processes — requirements engineering | ISO/IEC/IEEE | 2018 | 2018 | — | Normative basis |
| Markdown SRS template | jam01 | master | 2026 | <https://github.com/jam01/SRS-Template> | Informative (document structure) |
| Jesty server operations and API reference | This repository | — | — | [`jesty-server/README.md`](jesty-server/README.md) | Informative |
| Offline and online evaluation harness | This repository | — | — | [`tools/evaluate/README.md`](tools/evaluate/README.md) | Informative |
| hetrec2011-lastfm-2k dataset | GroupLens / Last.fm | 2011 | 2011 | <https://grouplens.org/datasets/hetrec-2011/> | Informative (offline benchmark) |
| Million Playlist Dataset | Spotify / AIcrowd | 2018 | 2018 | <https://www.aicrowd.com/challenges/spotify-million-playlist-dataset-challenge> | Informative (planned benchmark) |

### 1.5 Document Overview
Section 2 describes the product, its users and constraints. Section 3 states verifiable
requirements: external interfaces, functions, quality of service, compliance, design and
implementation constraints, and AI/ML requirements for the recommender. Section 4 maps each
requirement group to its verification method and evidence. Section 5 holds non-normative
material: repository layout, API summary, scoring details, evaluation results and screens.

## 2. Product Overview

### 2.1 Product Perspective
Jesty is a new, self-contained product rather than a replacement for an existing system.
It is a single server that any number of clients talk to over HTTP, with an optional job
runner for operator-configured imports; all clients and the server are released from the
same public repository.

```mermaid
flowchart TB
    Desktop["Desktop app (Tauri, macOS, Windows, Linux)"]
    Mobile["iOS app (SwiftUI)"]
    Android["Android app (Compose)"]
    Web["Browser"]
    API["Jesty server (ASP.NET Core)"]
    Runner["Optional job runner (user-configured CLI)"]
    DB[("PostgreSQL 16 library, users, plays")]
    Logs[("MongoDB 7 request logs")]
    Files["Music folder"]
    Releases[("GitHub Releases: installers + latest.json")]

    Desktop --> API
    Mobile --> API
    Android --> API
    Web --> API
    API --> DB
    API --> Logs
    API --> Files
    Runner --> Files
    Desktop -. "self-update" .-> Releases
```

- **Server** — ASP.NET Core minimal APIs on .NET 10, EF Core with PostgreSQL, MongoDB for
  logs and request history.
- **UI** — React 19 + TypeScript + Vite, shared by the browser and the desktop shell.
- **Desktop** — Tauri 2 (Rust) serving the UI over a loopback port, with a native window
  and the Tauri updater.
- **iOS** — SwiftUI, iOS 17+, background audio, AirPlay and CarPlay, disk-backed artwork cache.
- **Android** — Kotlin + Jetpack Compose, Media3 ExoPlayer, mirrored dark theme and core flows.
- **Databases** — both run from [`jesty-server/docker-compose.yml`](jesty-server/docker-compose.yml).

### 2.2 Product Functions
- Index a music folder and keep the catalogue current without rescanning everything.
- Stream tracks through short-lived tickets, with prefetch and a disk cache for instant skips.
- Personal and shared playlists with members, visibility, covers and ordering.
- Accounts with admin/user roles, invitations, open or closed registration and profiles.
- Presence: who is listening to what right now, plus same-account device transfer.
- Radio from the free Radio Browser directory, streamed directly without storing stations.
- A self-explaining hybrid recommender with filters, feedback and a content-aware cold start.
- Private messaging with text and song/artist/album/playlist cards, including a
  multi-recipient share dialog.
- Server-to-server sync with pairing codes, shared playlists and a read-only key.
- Listening parties with one shared queue and guest requests.
- Artist-level recommendation blocking.
- A listening log rich enough to evaluate the deployed recommender offline.
- Administration: stats, live logs, console, settings, one-click server update, network/tunnel setup.
- Four clients: the same React UI in a browser, a Tauri desktop app, a SwiftUI iPhone app and an Android Compose app.

### 2.3 Product Constraints
- **Server runtime**: .NET 10, PostgreSQL 16 and MongoDB 7; databases run through Docker Compose.
- **Clients**: Tauri 2 with Node 22+; SwiftUI targeting iOS 17+ and built with XcodeGen; Android with Kotlin 2 and JDK 17.
- **Storage**: audio lives in a single folder on the server's disk; there is no object store.
- **Network**: the server is a single node reachable over a LAN, Tailscale or a Cloudflare tunnel.
- **Catalogue**: no third-party music catalogue or cloud account; metadata enrichment uses free
  public APIs (Deezer, LRCLIB, Radio Browser).
- **No telemetry**: the product does not phone home; only the desktop updater reads the releases repo.
- **Licensing**: code signing is optional and not configured in this repository; App Store
  distribution is out of scope.

### 2.4 User Characteristics
- **Admin / operator** — owns the hardware and the music folder; installs the server, manages
  users and invitations, runs scans and metadata jobs, updates the server, configures the
  network mode. Comfortable with a shell and `systemd`; acts rarely but with full privilege.
- **Listener** — authenticates with an invite-created account and uses Home, Library, Playlists,
  Radio and Friends daily from a browser, the desktop app or an iPhone. No technical knowledge
  is assumed; the UI must work on a phone and on a desktop window.
- **Guests and shared listeners** — may receive a shared playlist or a profile link; they see
  only what the owner made public.
- **Researcher (the author)** — runs the offline and online evaluations, freezes snapshots and
  reports the numbers; needs reproducibility, not end-user features.

### 2.5 Assumptions and Dependencies
- The operator has a 64-bit Linux host (Raspberry Pi OS included) with Docker and `systemd`,
  and enough disk for the library.
- The operator is allowed to keep and stream the music that is in the folder.
- Deezer, LRCLIB and Radio Browser stay reachable and free to use without an API key; when
  they fail, the core library and playback still work.
- `ffmpeg` is available for the optional audio analysis job; the installer provisions it
  where possible.
- The desktop releases repository stays public and reachable for self-updates.
- Impact if a dependency is unavailable: metadata enrichment, lyrics, radio and audio analysis
  degrade; playback, playlists, accounts, presence and the recommender keep working.

### 2.6 Apportioning of Requirements
| Area | Primary component | Secondary | Release |
|------|-------------------|-----------|---------|
| Library, streaming, playlists, accounts, presence | `jesty-server` | `jesty-ui` | Current |
| Recommender and listening log | `jesty-server/Services` | `tools/evaluate/runner` | Current |
| Browser and desktop UI | `jesty-ui` | `jesty-desktop` | Current |
| Desktop window, tray, updater, packaging | `jesty-desktop` | `.github/workflows` | Current |
| iPhone client | `jesty-ios` | — | Current |
| Android client | `jesty-android` | — | Current |
| Installation, updates and service hardening | `jesty-server/scripts` | — | Current |
| Offline and online evaluation | `tools/evaluate` | — | Current |
| Track-level benchmark, code signing, App Store | — | — | Planned |

## 3. Requirements

### 3.1 External Interfaces

#### 3.1.1 User Interfaces
- **UI-01** The web UI shall provide Home, Library, Playlists, Radio, Friends and Profile
  views, with a sidebar that collapses to an icon rail on narrow windows.
- **UI-02** Home shall show recommendation shelves, an albums shelf, a "Listeners like you"
  shelf of what similar listeners play, and recently played, with a human-readable reason
  under every recommendation, and shall greet the listener by name with the time of day
  (Good morning, Good afternoon or Good evening). The Recommended for you shelf shall blend a few picks from
  every preset (For you, Right now, Rediscover, Deep cuts and Fresh) into one list instead
  of asking the listener to pick a preset. Every client shall show a bell with the new albums
  by the artists the listener plays. The desktop shell shall show its own version in the
  bottom-left corner of the Friends panel, read from the shell so it always matches the
  running build. The bell shall also list the playlists a synced server offers, with an Add
  button that opens the copied playlist.
- **UI-03** The player shall expose play/pause, next/previous, seek, volume, a reorderable
  queue, shuffle and repeat, and the current track's lyrics when available.
- **UI-04** The filter panel shall expose familiarity, hide-recent, liked artists, genre,
  era and mood controls, and show how many filters are active.
- **UI-05** Rows shall offer Play next, Add to queue, Like, Open album and More like this /
  Not for me without leaving the page.
- **UI-06** On phones the same album sheet, row actions (tap or long press) and a
  back-to-top button shall be available; the iOS app shall mirror these flows natively.
- **UI-07** The admin console shall expose setup state, account search, invites, library statistics,
  live request logs, diagnostics, update status and network/tunnel setup in the UI language
  and layout of the rest of the app.
- **UI-08** Opening an artist from a song row, its menu or an album sheet shall show the artist's
  photo and the whole discography Deezer knows about, while marking the albums the library
  actually holds; opening a held album shall switch to the album sheet. A track credited
  "A feat. B" shall belong to the lead artist's page, with the guest shown as text instead of
  becoming a link that opens a page holding a single track. A credit that lists collaborators
  with commas or semicolons ("A, B, C") shall open the first act's page ("T.I., Young Thug")
  unless it reads as one band: an ampersand or "and" joins its members ("Earth, Wind &
  Fire", "Crosby, Stills, Nash & Young"), or the "Name, The Something" pattern names one act
  ("Tyler, The Creator"). The artist lookup is cached and never writes to the library. The iPhone
  app shall offer the same artist sheet, with a horizontally scrolling album shelf, a lazy track
  list that previews a limited number of songs and expands on request, and the same lead-artist
  rule for guests.

#### 3.1.2 Hardware Interfaces
- **HW-01** The server shall run on 64-bit Linux hosts, including Raspberry Pi OS 64-bit,
  and shall not require a sound card; decoding happens on the clients.
- **HW-02** Clients shall use the platform's default audio output (browser, Tauri webview or
  iOS audio session) and support background audio on iOS and macOS.

#### 3.1.3 Software Interfaces
- **SI-01** The server shall expose a JSON REST API under `/api`, authenticated with a bearer
  JWT for all endpoints except login, register, refresh and health. The endpoint groups are
  listed in Appendix B.
- **SI-02** Audio shall be served only through a short-lived playback ticket obtained from
  `POST /api/songs/{id}/playback`; the stream endpoint shall reject expired or foreign tickets.
- **SI-03** Library and user data shall be stored in PostgreSQL 16 through EF Core, with
  migrations applied at startup; request and application logs shall be stored in MongoDB 7.
- **SI-04** Metadata enrichment shall call the public Deezer API without an API key; lyrics
  shall come from LRCLIB; radio search and stations shall come from the Radio Browser
  directory. Failures in these services shall not prevent playback or authentication.
- **SI-05** The audio analysis job shall call `analyze-audio.py` with the configured Python
  interpreter.
- **SI-06** The server shall integrate with `systemd` for start/restart and with the
  root-owned `jesty-update` helper for self-update; it shall support LAN, Tailscale and
  Cloudflare tunnel modes.
- **SI-07** The desktop app shall read its update manifest (`latest.json`) from the latest
  GitHub release in this repository and shall verify the minisign signature before
  installing an update.

### 3.2 Functions

**Library management**
- **FR-LIB-01** The server shall index a configured music folder (artist, album, genre, year
  from TagLib#) and keep the index incremental: a startup scan shall only run when the file
  count changed.
- **FR-LIB-02** The scanner shall strip artist prefixes and upload markers from imported
  titles and shall leave manually edited titles untouched.
- **FR-LIB-03** The UI shall allow editing, uploading and deleting files through the API. The
  edit dialog shall suggest the album names already in the library (the song's own artist first)
  and shall save the text fields; when the album changes, the server shall move the file into
  `<Music:Root>/<album>` and update its stored path. The move is best-effort: a missing file or
  an existing file with the same name leaves the file in place while the metadata still saves.
- **FR-LIB-04** The admin shall be able to force a full rescan that re-reads every file's tags.
  A full rescan shall also file the tracks that already have an album name but still sit loose in
  the library root (or in "Unknown Album") into `<Music:Root>/<album>`; folders the user created
  and placeholder album names shall be left alone, and the routine count check shall skip this
  pass so opening the client does not walk every folder.
- **FR-LIB-05** The metadata job shall fill missing genres and album names from Deezer, adopt
  Deezer's album cover, and only accept an album when both title and artist match; placeholder
  genres such as "Music", "Unknown" or "Other" shall be ignored. The job shall also fetch an
  album cover for a song whose tags are already complete, when the file carries no embedded
  picture (a purchased track often embeds none), and shall remember the attempt so a song Deezer
  cannot answer for is not asked again until the retry window passes.
- **FR-LIB-06** The server shall serve embedded or fetched artwork and lyrics (LRCLIB) for the
  player and the library views.
- **FR-LIB-07** On demand, the server shall analyse audio and store BPM, energy, valence,
  danceability, brightness and acousticness per track for mood filters and content similarity.
- **FR-LIB-08** The albums shelf shall group tracks by album name, ignoring punctuation and
  differing track artists, and show "Various artists" when needed.
- **FR-LIB-09** The admin shall be able to stop a running audio analysis; stopping shall kill
  the analyser process and mark the run as cancelled, while the tracks already checkpointed by
  the analyser shall be imported so a later run skips them. A job started before the client
  restarted shall still appear in the activity bar, and one status endpoint failing shall not
  hide the other job or raise an error while the other status still answers.
- **FR-LIB-10** The library, a playlist and the add-songs sheet shall render in chunks and load
  the next chunk when the last rendered row appears (infinite scroll), so a 3,000-song
  collection opens without building every row; on the web the next 30-row page is appended when
  the footer sentinel scrolls into view. Changing the search, sort or liked filter shall start
  again from the first chunk.
- **FR-LIB-11** The iPhone activity bar shall follow both the metadata lookup and the audio
  analysis from any tab, showing the processed and total counts with a progress bar, and shall
  let the admin hide the bar without stopping the job. Starting the analysis from the profile
  page shall update the bar immediately.
- **FR-LIB-12** The Library and Liked songs collections shall accept a custom cover image. The
  Library cover is shared across the server and only an administrator can replace or remove
  it; each listener can set a private cover for their own Liked songs.

**Server sync and pairing**

- **FR-SYNC-01** An administrator shall be able to register another Jesty server by its address
  and a sync key, or by pasting a one-line pairing code (like a party code) that carries both.
  The peer shall stay saved, listed with its last sync time and error, removable, and a sync
  shall be startable or cancellable.
- **FR-SYNC-02** Each server shall expose a random sync key that another server presents in
  `X-Jesty-Sync-Key`; the key shall be compared in constant time, only generated when an
  administrator opens the sync panel, rotatable, and never grant anything but read access to the
  library manifest and the audio files.
- **FR-SYNC-03** A sync shall copy the songs the local library does not have, matching an
  existing song by normalised title and artist (ignoring case, punctuation and diacritics) whose
  duration differs by no more than a few seconds, so nothing is downloaded twice while a live
  version or a different recording is not mistaken for a duplicate. The matching pass shall be
  skipped entirely when the local library is empty. Downloaded files keep their original name,
  are filed under the album folder when the album is known, never overwrite an existing file,
  and are indexed by the scanner before any playlist points at them.
- **FR-SYNC-04** The peer's public playlists shall become a shared list for the whole server.
  Every listener shall see the list, look inside a playlist (its tracks, with the ones that could
  not be copied marked) and then decide: adding copies it into the listener's own library with
  the tracks that were actually copied and opens it straight away, while "Not for me" keeps it
  available but stops it from being counted as new. The bell shall show how many playlists are
  waiting and open the browser.
- **FR-SYNC-05** The administrator profile and the server panel shall show a QR code that
  pairs a phone with the server, created only when the administrator asks for it: the code
  encodes `jesty://connect` with the server address and, when invitations are required, a
  reusable invite code. The address shall be the public tunnel host when one is running and the
  server's LAN address otherwise. The iPhone app shall scan that code with the camera or open a
  `jesty://connect` link and fill in both values on the sign-in screen, and its admin panel shall
  also show the same QR (drawn by the server) so one phone can pair another.
- **FR-SYNC-06** A shared playlist that no sync has refreshed for the retention window shall be
  removed automatically (7 days by default, `Sync:SharedPlaylistRetentionDays`, 0 disables the
  expiry). Every sync re-stamps the playlists it still sees, so an offer the peer keeps sharing
  never expires; one the peer dropped stays available for the remaining window. Offers a listener
  added or dismissed are kept so the bell never asks twice, and a playlist copied into a
  listener's library is never removed by the expiry.

**Streaming and playback**
- **FR-STREAM-01** The client shall never hold a permanent file URL; every stream shall use a
  short-lived ticket scoped to one track and the authenticated user.
- **FR-STREAM-02** The web and iPhone clients shall prefetch the next six tracks and keep the
  previous two in a disk cache capped at nine tracks including the one playing, following the
  active queue so the Home shelf or Up Next tuner decides what is warmed. The same
  window shall warm the cover art, and the iPhone lock screen shall show the sharpened crop for
  the next tracks. A long radio session shall not accumulate audio, and generated queues shall
  top up before they run out.
- **FR-STREAM-03** The player shall let the listener cancel background downloads.
- **FR-STREAM-04** The Radio tab shall search Radio Browser by name, country and genre and
  stream stations directly; stations shall not be persisted in the library.
- **FR-STREAM-05** Skipping and going back shall start playback without a network round trip
  when the track is cached.
- **FR-STREAM-06** Right-clicking or long-pressing a queued track shall offer Replace with
  another and Remove from queue; the playing track shall stay in place, and a replacement
  shall keep the slot's position, on both the web and the iPhone client. Replacing the same
  slot again shall not offer a track that was already swapped out of it, so repeated presses
  cycle through the catalogue instead of the same two songs. Play next shall put a
  track directly after the one playing and Add to queue shall append it after the existing
  tail, and both edits shall survive a radio fill that is still in flight.
- **FR-STREAM-07** Right-clicking or long-pressing a song shall offer the actions valid in that
  place: Play, Play next, Add to queue, Like or Remove from liked, Add to playlist with a list
  of playlists to choose from, Open album, and where relevant More like this, Not for me,
  Remove from this playlist, Delete song (admin) and the queue actions. On the web the playlist
  list replaces the menu content so the same menu works under a long press on a phone.
- **FR-STREAM-08** Shuffle shall be available only for a queue the listener chose (a playlist
  or an album with more than one track). It shall be disabled and visually inactive for a live
  station, for a queue owned by the recommendation radio (a single song or a Home pick) and for
  a party guest, on both the web and the iPhone client.
- **FR-STREAM-09** Previous shall restart the track playing. Only a press in its first five
  seconds shall step to the previous track, and on the first track it shall still rewind, on
  both the web and the iPhone client.
- **FR-STREAM-10** On the web, the desktop app and the iPhone, a track row in the Library, a
  playlist, an album or Similar songs shall be swiped right to add the track to the end of the
  queue (green) and left to play it next (violet); the web and desktop use a horizontal mouse
  or touchpad drag, neither swipe shall use the red accent, and only a clearly horizontal drag
  shall engage the gesture so scrolling and click/double-click to play keep working.

**Playlists**
- **FR-PL-01** Listeners shall create personal playlists and shared playlists with members.
- **FR-PL-02** Owners shall switch a playlist between public and private; members shall be able
  to leave a shared playlist; private playlists and covers shall not be readable or copyable by
  non-members or non-owners.
- **FR-PL-03** Playlists shall support custom covers, explicit ordering, duplicate tracks and
  adding/removing songs from the UI.
- **FR-PL-04** Deleting or leaving a playlist shall also remove its downloaded copy from the
  current device, unless another downloaded playlist still needs the same tracks; the iPhone
  downloads list shall also offer a per-playlist Remove for copies left behind by an older
  version or by a playlist deleted elsewhere.

**Accounts and access**
- **FR-ACC-01** The system shall support `Admin` and `User` roles, with the first account on an
  empty server becoming the admin.
- **FR-ACC-02** Admins shall create invitation codes with a maximum number of uses and an
  expiry; registration shall honour both limits.
- **FR-ACC-03** Registration shall be switchable between open and invite-only.
- **FR-ACC-04** Listeners shall change their email, password and avatar and shall see their
  profile; accounts are discovered through the user search.
- **FR-ACC-05** Repeated failed logins shall lock the account for a cooldown period.

**Presence and devices**
- **FR-PRES-01** The server shall show who is listening to what right now on this server as
  passive presence; playback stays per device unless the user starts a listening party.
- **FR-PRES-02** Presence shall be tracked per client so an idle tab cannot overwrite the
  device that is playing.
- **FR-PRES-03** A same-account device menu shall transfer playback and pause the other devices.
- **FR-PRES-04** Listeners shall host or join a listening party that shares one queue, track
  and position across devices, with guests asking the host to skip, seek, add songs or reorder
  the shared queue. Every client shall prefetch the party queue like any other queue, as host
  or as guest. A follower shall extrapolate the host's position from the moment the snapshot
  arrived, use it when the stream opens, and correct drift above about a second on every poll,
  so a slow load no longer leaves a guest behind the party.

**Search, filters and navigation**
- **FR-SEARCH-01** Library search shall filter the loaded library instantly as the listener
  types.
- **FR-SEARCH-02** Home's Recommended for you shelf shall blend a few tracks from each preset
  (For you, Right now, Rediscover, Deep cuts, Fresh) behind one list, with the reason each
  track was chosen, and shall keep applying the familiarity, hide-recent, liked-artists, genre,
  era and mood filters.
- **FR-SEARCH-03** The mood filter shall use two sliders (Calm↔Intense, Dark↔Bright) and shall
  only consider analysed tracks.
- **FR-SEARCH-04** On a phone, every search screen shall show a search field; typing shall pin it
  to the top of the screen, step the page header aside and render the matching results beneath
  it, without scrolling past the header. Home and Library searches shall also return matching
  accounts and open their public profile. The iPhone Home tab and the mobile web layout share
  this pinned behaviour.

**Recommendations**
- **FR-REC-01** The recommender shall combine four signals: the listener's taste profile,
  playlist co-occurrence, similar listeners and content similarity (audio + genre).
- **FR-REC-02** The score shall be
  `2·log(1+artist) + 1.2·log(1+album) + 1.5·log(1+co-occurrence) + 2·log(1+neighbours) + content + seed`,
  weighted by recency and engagement (a full listen counts most, a quick skip counts against the
  track and its artist), multiplied by the bounded live-session fit and the chosen familiarity and
  mood filters, and reduced by an artist penalty applied while picking.
- **FR-REC-03** A shelf shall return twelve songs and up to eight albums, keeping at most one
  track per artist and per album across the whole shelf so one act cannot fill it.
- **FR-REC-04** Every recommendation shall carry a human-readable reason that names the signal
  that drove it.
- **FR-REC-05** Listeners shall be able to send More like this and Not for me; the reaction
  shall affect the next ranking and be stored for evaluation. Not for me shall hide the track
  and its artist from every shelf, including the exploration slots and the community shelf, so
  a rejected discovery does not reappear after a refresh.
- **FR-REC-06** With no history, the shelf shall spread picks across centred sound profiles and
  distinct genres instead of returning one album; with a mood filter it shall rank by closeness
  to that mood.
- **FR-REC-07** Content similarity shall use an adjusted cosine over centred 30-dimensional audio
  vectors (energy, valence, danceability, brightness, acousticness, tempo, 12 MFCC means and 12
  MFCC deviations, with c0 skipped in both MFCC blocks), treat a missing dimension as unknown,
  score the mood and timbre blocks separately and blend them 45/55 (falling back to whichever
  block is present), skip tempo when BPM is missing, clamp to `max(0, cos)`, blend audio 75/25
  with genre (sibling genres fall back to 0.6), and use a weight that decreases as history grows
  (`w(n) = 1.0 + 2.5·e^(−n/15)`).
- **FR-REC-08** A radio endpoint shall generate an endless seeded stream from the same model.
- **FR-REC-09** The radio shall apply the Home filters and the track that started the queue:
  content similarity to that track (up to 2.5) and the tracks played within three places of it in
  the same listening session (forward counting more than backward, aggregated per artist,
  `6·log(1+weight)`, decayed with the same 30-day half-life) shall shape the next picks, so a new
  start changes the stream and a learned pairing can cross genres. The first picks shall stay in
  the seed's lane (its sound, sibling genres and session neighbours), liked tracks shall be
  eligible in radio, and with no history the picks shall follow the starting track's genre and
  sound before falling back to the newest music.
- **FR-REC-10** Home shall show a community shelf of tracks other listeners play that the
  listener has not heard, weighted by the similarity of their play histories (a decayed cosine
  over played songs) so similar taste counts more than raw popularity; a listener with no
  history yet shall see the most-played tracks instead. The Home content filters and
  "Not for me" shall apply to it.
- **FR-REC-11** The server shall check Deezer once a day for new albums and EPs by the artists
  on each listener's history (plays and likes, not only the library), cache the result per
  artist, and expose it at `GET /api/notifications/releases`; a client shows the unread count
  and the list, and iOS receives an APNs alert for releases not announced yet. The day the bell
  was last opened shall be stored on the server per account (`GET` and `POST
  /api/notifications/releases/seen`, never moving backwards), so opening it on one device clears
  the badge on every other device.
- **FR-REC-12** A play shall count by engagement: a full listen weighs most, a partial listen
  less, a quick skip lowers the track and artist affinity without ever making it negative, and a
  play whose completion never arrives stays a weak positive instead of a skip. A play that
  followed a recommendation queue partly echoes the model back to itself, so it shall weigh
  less than a track the listener chose by hand; histories written before the origin was
  recorded keep their full weight.
- **FR-REC-13** A seeded station shall follow the live session: plays since the station's own
  start — the client sends that moment with each request, falling back to the seed's latest
  play — and no older than 45 minutes move the profile with the listener, while a station
  younger than ten minutes whose seed play is not logged yet shall treat the seed itself as
  the live anchor. Tracks skipped in the window shall push their artist and genre away, as a
  bounded multiplier, so a new direction is not buried by a large older history.
- **FR-REC-14** The queue view shall offer an Up Next tuner with All, Similar, Familiar and
  Discover (the web client also offers Chill and Upbeat); choosing one shall keep the playing
  track, replace the radio tail from that track, and regenerate it with the matching familiarity
  or energy/valence controls, on both the web and the iPhone client. Discover shall exclude
  liked tracks, while Familiar shall treat a like as a known track and soften the recent-play
  cooldown.
- **FR-REC-15** Right-clicking or long-pressing a song shall offer Similar songs: a list ranked
  by content similarity to that song alone, ignoring the listener's history, likes and Home
  filters, so familiar and unfamiliar tracks compete equally. The list shall carry a reason per
  row and shall play as its own queue, on both the web and the iPhone client.
- **FR-REC-16** Home shall reserve about a third of the shelf (four slots) for pure exploration:
  tracks the listener has never played, by artists with at most one play, ranked only on 30-day
  audio similarity, genre family and playlist co-occurrence — never on artist or album affinity —
  so the long tail of the library surfaces. The explore picks shall be spread through the shelf,
  not dumped at the end.
- **FR-REC-17** Home and radio shall sample from the strongest candidates with seeded
  Gumbel-Top-K rather than always taking the strict argmax, so the order rotates (every three
  hours on Home, once per station on radio) while the best picks still win most often. With no
  seed — the offline evaluator, tests — the ranking shall stay fully deterministic. An explicit
  Refresh picks action shall send a nonce (`refresh` on `GET /api/home`) that the server turns
  into a new seed, so the shelf re-rolls immediately without treating every request as a new
  selection.
- **FR-REC-18** The radio shall penalise a repeated artist firmly
  (`score / (1 + 1.6·currentCount)`), keep the same artist at least five picks apart when the
  pool allows it without breaking the seed lane's opening picks, and make one pick in four a
  pure-explore track (FR-REC-16). The explore pick shall follow the station's seed: similarity to
  the seed track's sound and genre family joins the 30-day profile, so a chill station does not
  drop a metal newcomer into the queue.
- **FR-REC-19** Home shall remember the tracks it showed for 72 hours and cool down — without
  dropping — a track shown twice with no play since (×0.55), so the shelf refreshes on its own
  even when the listener never presses Not for me. The cooldown shall also apply to the explore
  picks, and Home shall ask for twice the explore slots before the artist/album cap so a
  duplicate cannot leave it short.

**Listening log**
- **FR-LOG-01** Every play shall write one `play_events` row with `played_at`, `session_id`,
  `source`, `source_id`, `recommendation_reason`, `recommendation_rank`, `device`, `ended_at`,
  `listened_seconds`, `duration_seconds`, `completed` and `skipped`.
- **FR-LOG-02** The client shall rotate the session id after a 30-minute gap; older rows
  without a session id shall be grouped by the same gap during analysis.
- **FR-LOG-03** The server shall derive `completed`/`skipped` from the reported listened
  seconds and the duration (30 seconds or half the track, whichever is shorter), so a client
  cannot report a four-second listen as completed.
- **FR-LOG-04** Plays without a client report shall keep `completed`/`skipped` as `NULL`
  instead of being treated as skips.

**Administration and operations**
- **FR-ADM-01** The admin console shall expose server statistics, live request logs, a console,
  settings, diagnostics and library job status.
- **FR-ADM-02** The Server update card shall show when the checkout is behind its upstream,
  and shall only start the update through `systemctl`.
- **FR-ADM-03** Setup shall cover network mode (LAN, Tailscale, Cloudflare tunnel), restart and
  tunnel start/stop.
- **FR-ADM-04** Starting a library job while another runs shall be rejected with `409`.

**Imports**
- **FR-IMP-01** The API shall accept audio uploads of WAV, MP3, FLAC, M4A, AAC, OGG and OPUS up
  to 250 MB each, save them without overwriting and index them.

**Clients**
- **FR-CLI-01** The desktop app shall own a native window, persist the player volume, keep
  playing when the window is closed (tray), quit from the tray, stay single-instance, and
  update itself from the public releases repository.
- **FR-CLI-02** The iOS app shall target iOS 17+, keep playing in the background, report each
  play's listened seconds with the same session id as the web (closing the row on track change,
  pause outside the app, sign-out and termination), and cache artwork on disk.
- **FR-CLI-03** The browser, desktop and iOS clients shall use the same API and expose the same
  Home, Library, Playlists, Radio and Friends capabilities.

**Messages**
- **FR-MSG-01** Every account shall appear in the Friends bar on the right, newest online first,
  with its avatar and status: the current track while playing, Idle when online without a track,
  and Offline when there is no recent presence. Clicking a friend shall open that conversation
  directly; a small profile button on the row shall open their profile.
- **FR-MSG-02** Accounts shall exchange private messages. A message is text or a card — song,
  artist, album or playlist — with an optional note, a timestamp and a read marker, and the
  conversation shall show the cards with artwork and a Play/Open action. An album that is not on
  the server may be sent by its Deezer card; it keeps its Deezer artwork and clicking it opens the
  album page on Deezer.
- **FR-MSG-03** A Send to a friend action shall be available from the song context menu, the
  artist page, the album dialog and the playlist page, opening a searchable friend picker and a
  preview of the card before sending. Unread conversations shall badge the Messages item.
- **FR-MSG-04** A playlist card sent in a message shall be openable and copyable by the two
  accounts in that conversation even when the playlist is private; nobody else may read it.

### 3.3 Quality of Service

#### 3.3.1 Performance
- **QR-PERF-01** Ranking shall run in memory over indexed queries; the recommender shall not
  scan the music folder per request.
- **QR-PERF-02** Playback shall start from cache for the previous two tracks and the prefetched
  tracks, so a skip does not wait on the network.
- **QR-PERF-03** Library scans shall be incremental; a full rescan shall be an explicit admin
  action.
- **QR-PERF-04** Uploads shall be bounded by file size (250 MB per request), so a single
  upload cannot consume the host indefinitely.

#### 3.3.2 Security
- **QR-SEC-01** Access tokens shall be JWTs valid for 15 minutes; refresh tokens shall be
  rotated on use and the web client shall coalesce concurrent refreshes so a rotated token is
  not replayed.
- **QR-SEC-02** The API shall rate-limit authentication and other sensitive routes per client
  IP, and shall be trusted-proxy aware so a reverse proxy or tunnel does not collapse every
  client into one bucket.
- **QR-SEC-03** Accounts shall lock after five consecutive failed logins.
- **QR-SEC-04** Playback URLs shall be short-lived and ticket-scoped; stream requests shall be
  authorised per user and per track.
- **QR-SEC-05** Private playlists, covers and profiles shall not be readable, copyable or
  enumerable by users who do not own them or share the playlist.
- **QR-SEC-06** The service account shall not be in the `docker` group and shall not have sudo
  rights on `git` or on the installer; updates shall go through the root-owned helper after the
  checkout is proven clean and fast-forwarded.
- **QR-SEC-07** Uploads shall be size-checked, extension-checked and served with
  `X-Content-Type-Options: nosniff`; temporary installer files shall use unpredictable names.
- **QR-SEC-08** The product shall not send usage telemetry; only the desktop updater contacts
  the public releases repository.

#### 3.3.3 Reliability
- **QR-REL-01** `jesty.service` shall restart automatically after a crash or reboot.
- **QR-REL-02** PostgreSQL and MongoDB containers shall restart unless stopped and keep their
  volumes across restarts.
- **QR-REL-03** An update shall publish into a staging directory, swap atomically, health-check
  the new build, and roll back to the previous build if the check fails.
- **QR-REL-04** EF migrations shall run on startup so a schema change needs no manual step.
- **QR-REL-05** `GET /health` shall report readiness without touching the music folder or
  external services.

#### 3.3.4 Availability
- **QR-AVAIL-01** The server shall support LAN, Tailscale and Cloudflare tunnel modes, with the
  API bound to loopback in tunnel mode and the tunnel forwarding to it.
- **QR-AVAIL-02** The deployment is a single node; the database containers and the service are
  the only required processes, so a reboot restores the system without manual steps.
- **QR-AVAIL-03** An update shall only cost a service restart of a few seconds; the previous
  build remains on disk until the new one passes its health check.

#### 3.3.5 Observability
- **QR-OBS-01** The server shall log to the console and to MongoDB, and the admin UI shall
  stream recent request logs.
- **QR-OBS-02** The admin console shall show library statistics, job status, update state and
  system diagnostics (CPU, memory, disk, uptime).
- **QR-OBS-03** Update and import failures shall surface a human-readable reason in the UI
  instead of a bare exit code.

### 3.4 Compliance
- **CR-01** Music in the library shall be content the operator is legally allowed to keep;
  the product shall not circumvent DRM.
- **CR-02** The offline benchmark shall be used under its research licence, and the Million
  Playlist Dataset only after accepting its terms; derived datasets shall not be committed.
- **CR-03** Personal data (accounts, play history) shall stay on the operator's hardware; the
  product shall not share it with third parties beyond the metadata, lyrics and radio requests
  the operator triggers.
- **CR-04** Externally fetched assets (covers, lyrics) shall be attributed by their services'
  terms; the product shall not vendor a third-party catalogue.
- **CR-05** The project shall state that code signing and App Store distribution are not
  configured, so users are not led to expect signed installers.

### 3.5 Design and Implementation

#### 3.5.1 Installation
- **DR-INST-01** The server shall install on Debian/Ubuntu, Fedora, Arch and Raspberry Pi OS
  (64-bit) with one command, `sudo ./jesty-server/scripts/install.sh`, which provisions Docker,
  the .NET 10 runtime, ffmpeg and Python, publishes the API and registers `jesty.service`.
- **DR-INST-02** The installer shall generate `.env` with a database password and a JWT signing
  key, start PostgreSQL and MongoDB, and record the checkout path for updates.
- **DR-INST-03** The installer shall support `--dir`, `--data`, `--music`, `--port`, `--user`,
  `--music-from`, `--env-file`, `--tailscale`, `--repo`, `--branch` and `--update`.
- **DR-INST-04** A developer shall be able to run the API and UI locally as described in
  Appendix A.
- **DR-INST-05** Client builds shall be reproducible with `xcodegen generate` for iOS,
  `npm run dev`/`npm run build` for desktop, and `npm ci` for the UI.

#### 3.5.2 Build and Delivery
- **DR-BUILD-01** The server shall build with `dotnet publish` in Release configuration.
- **DR-BUILD-02** The release pipeline shall be triggered by `v*` tags, build every
  platform (server, web, desktop, Android and iOS), and publish the installers plus
  `latest.json` to the GitHub release in this repository.
- **DR-BUILD-03** The pipeline shall create the release before building and shall write the
  updater manifest once at the end from all published desktop assets.
- **DR-BUILD-04** CI actions shall be pinned by commit SHA where they can reach signing
  secrets.

#### 3.5.3 Distribution
- **DR-DIST-01** The server shall be packaged as a published directory plus a `systemd` unit and
  its Docker Compose databases; clients shall be distributed as a web bundle, a Tauri installer
  and an Xcode-built iOS app.
- **DR-DIST-02** Source and binaries shall be public; the desktop updater manifest
  (`latest.json`) shall be published alongside the release binaries.

#### 3.5.4 Maintainability
- **DR-MAINT-01** The repository shall be split into `jesty-server`, `jesty-ui`,
  `jesty-desktop`, `jesty-ios`, `tools/evaluate` and `.github/workflows` (Appendix A).
- **DR-MAINT-02** Database schema changes shall be EF migrations committed with the code.
- **DR-MAINT-03** The READMEs shall document installation, operations, the API and the
  evaluation harness; this SRS shall document requirements and verification.
- **DR-MAINT-04** Automated suites shall cover the server, the UI, the evaluation logic and the
  desktop shell (Section 4).

#### 3.5.5 Reusability
- **DR-REUSE-01** The ranking shall live in `RecommendationCore`, shared by the API and the
  evaluation runner, so the evaluated model is the deployed model.
- **DR-REUSE-02** The React UI shall be reused by the browser and by the Tauri desktop shell.
- **DR-REUSE-03** Evaluation metrics and session grouping shall be shared between the Python
  harness and the C# runner where definitions must match.

#### 3.5.6 Portability
- **DR-PORT-01** The server shall run on any 64-bit Linux with .NET 10 and Docker; the
  installer shall cover the supported distributions listed in DR-INST-01.
- **DR-PORT-02** The desktop app shall run on macOS, Windows and Linux; the web UI shall run in
  current evergreen browsers.
- **DR-PORT-03** The iOS app shall support iOS 17 and later on iPhone.

#### 3.5.7 Cost
- **DR-COST-01** The product shall run on hardware the operator already owns, with no cloud
  account, subscription or per-request fee; external services shall be free and keyless where
  possible.

#### 3.5.8 Deadline
- **DR-DEADLINE-01** There is no contractual delivery date; the dissertation submission defines
  when the evaluation numbers are frozen and reported.

#### 3.5.9 Proof of Concept
- **DR-POC-01** The proof of concept is the daily-use deployment on a Raspberry Pi with a
  handful of listeners, plus the offline and online evaluations; success means the server
  serves music and records plays for days without manual intervention, and the evaluation
  reproduces the reported numbers from a frozen snapshot.

#### 3.5.10 Change Management
- **DR-CHANGE-01** Changes shall land on `main` through reviewed commits; schema changes carry
  a migration, behaviour changes carry a test, and user-visible changes update the READMEs.
- **DR-CHANGE-02** Releases shall be tagged (`v*`) so the updater manifest and the
  published binaries stay traceable.

### 3.6 AI/ML

#### 3.6.1 Model Specification
- **ML-MODEL-01** The recommender is a deterministic, in-process hybrid scorer (no external
  model service): inputs are the library catalogue, the listener's likes, playlist entries,
  plays and feedback, analysed audio features and genres; outputs are a ranked list with a
  reason per item.
- **ML-MODEL-02** The model shall be evaluated with recall@k, NDCG@k and MAP@k (plus coverage
  and novelty offline) against `Completed == true` plays, with rolling-origin splits online.
- **ML-MODEL-03** The evaluation shall use the same `RecommendationCore` as production, and
  each ablation (content, recency, diversity off) shall be reportable in one run.
- **ML-MODEL-04** Model versions are source revisions; the frozen snapshot plus the reported
  tables identify the evaluated state.

#### 3.6.2 Data Management
- **ML-DATA-01** The catalogue is the operator's folder plus TagLib# metadata; enrichment data
  from Deezer and audio features from `analyze-audio.py` are stored with the track.
- **ML-DATA-02** The listening log and feedback are the evaluation data; they stay on the
  operator's database and are exported only as a local snapshot.
- **ML-DATA-03** Evaluation splits shall filter every table by its own timestamp (plays, likes,
  playlist entries, feedback, song index time) so future data cannot leak into training.
- **ML-DATA-04** Dataset files and result exports shall not be committed.

#### 3.6.3 Guardrails
- **ML-GUARD-01** Mood filters shall only rank tracks with analysed features; unanalysed tracks
  shall contribute no audio score and shall not be silently treated as neutral.
- **ML-GUARD-02** Content similarity shall be clamped and centred so unrelated loud tracks do
  not receive an inflated bonus; the content weight shall decay with history size.
- **ML-GUARD-03** Feedback shall be honoured: "Not for me" hides the track and cools its artist
  and album; already liked or rejected songs shall not be scored as missed recommendations in
  the discovery evaluation.
- **ML-GUARD-04** Placeholder genres shall be ignored in ranking and filters.
- **ML-GUARD-05** Reasons shall name the weighted contribution that actually drove the pick,
  not a raw sub-score.

#### 3.6.4 Ethics
- **ML-ETH-01** Recommendations shall be explainable to the listener in plain language and
  controllable through filters and feedback.
- **ML-ETH-02** The system shall not infer or expose sensitive attributes and shall not share
  listening data with third parties.
- **ML-ETH-03** Evaluation limitations (mutable metadata, feedback upserts, no song tombstones,
  artist-level offline benchmark) shall be stated alongside the numbers.

#### 3.6.5 Human-in-the-Loop
- **ML-HITL-01** Metadata and audio analysis shall start automatically after an upload, and
  the admin may also start them by hand; an upload shall not run while a metadata job is active.
- **ML-HITL-02** The listener shall be able to override the shelf with filters, mood
  sliders, More like this and Not for me.
- **ML-HITL-03** Server updates shall require an explicit admin action and shall be blocked
  while a listening party has listeners.

#### 3.6.6 Model Lifecycle and Operations
- **ML-LIFE-01** Model changes ship with the server build and are evaluated offline and online
  before being reported; no retraining pipeline or model registry is required.
- **ML-LIFE-02** The online evaluation shall run from a frozen snapshot by default and offer
  `--refresh` to freeze a new state, so reported numbers are reproducible.
- **ML-LIFE-03** Ablation and sensitivity runs (`--measure all`, `--content-mode discovery`)
  shall be available to show which signal drives the result.

## 4. Verification

| Requirement ID | Verification Method | Test/Artifact Link | Status | Evidence |
|----------------|---------------------|--------------------|--------|----------|
| UI-01 – UI-08 | Manual UI walkthrough (desktop and phone widths) | `jesty-ui`, `jesty-ios` | Verified | Used daily on the deployed server |
| HW-01 – HW-02 | Manual | Deployment on Raspberry Pi; background audio on iOS | Verified | Daily use |
| SI-01 – SI-07 | Integration tests + manual API calls | `jesty-server/tests`, Appendix B | Verified | Suite green; API used by three clients |
| FR-LIB-01 – FR-LIB-12 | Unit tests + manual | Server suite; Library tools UI | Verified | Incremental scan, metadata, rescan, collection covers and cancel exercised on the Pi |
| FR-SYNC-01 – FR-SYNC-06 | Unit tests + manual | Server suite (sync service, key check); Profile › Server | Verified | Key comparison, duplicate matching, shared playlist copy and retention covered by tests |
| FR-STREAM-01 – FR-STREAM-09 | Integration tests + manual | Server suite; player behaviour | Verified | Tickets, prefetch, cancel, shuffle and previous exercised |
| FR-PL-01 – FR-PL-04 | Unit tests | Server suite (playlist service) | Verified | Includes private-playlist access tests |
| FR-ACC-01 – FR-ACC-05 | Unit tests | Server suite (auth, invites) | Verified | Lockout, rotation and invite limits covered |
| Invite use-count under concurrent registration | Unit tests + design | `AuthService.RegisterAsync` | Verified | Registration is serialized so the check and increment cannot interleave |
| FR-PRES-01 – FR-PRES-03 | Manual | Two browsers + phone | Verified | Presence and transfer exercised |
| FR-SEARCH-01 – FR-SEARCH-04 | UI tests + manual | `jesty-ui` tests | Verified | Filter state covered by UI tests; phone search pinned on Home |
| FR-REC-01 – FR-REC-19 | Unit tests + offline/online evaluation | `RecommendationCore` tests; `tools/evaluate`; release and APNs tests | Verified | Offline table in Appendix D; online runner reproducible; push needs an APNs key |
| FR-MSG-01 – FR-MSG-04 | Unit + UI tests | `MessagingServiceTests`; `MessagesView` and share UI tests | Verified | Card validation, unread counts, private-playlist access, Friends bar and share flow covered |
| FR-LOG-01 – FR-LOG-04 | Unit tests | Server suite (listening log) | Verified | Session grouping and completion derivation covered |
| FR-ADM-01 – FR-ADM-04 | Manual | Admin UI | Verified | Update card blocked during a listening party |
| FR-IMP-01 | Unit tests + manual | Server suite | Verified | Upload size limit covered |
| FR-CLI-01 – FR-CLI-03 | Manual builds + smoke tests | Tauri build; Xcode simulator build | Verified | Desktop tray and iOS background play tested |
| QR-PERF-01 – QR-PERF-04 | Code review + manual | Ranking and upload tests | Verified | In-memory ranking; upload size cap enforced |
| QR-SEC-01 – QR-SEC-08 | Unit tests + manual audit | Server suite; sudoers helper; install script | Verified | Token rotation, IDOR, tunnelled proxies and update helper covered |
| QR-REL-01 – QR-REL-05 | Manual + unit tests | `systemd` units; health endpoint | Verified | Restart, rollback and migrations observed |
| QR-AVAIL-01 – QR-AVAIL-03 | Manual | LAN, Tailscale and tunnel deployments | Verified | All three modes used |
| QR-OBS-01 – QR-OBS-03 | Manual | Admin console and logs | Verified | Live logs and diagnostics used |
| CR-01 – CR-05 | Review | README and deployment policy | Verified | Stated in this document and the server README |
| DR-INST-01 – DR-INST-05 | Manual | `install.sh`; client build commands | Verified | Installer used on the Pi; clients built locally |
| DR-BUILD-01 – DR-BUILD-03 | CI + manual | `.github/workflows/release.yml` | Verified | Release workflow exercised |
| DR-BUILD-04 | Review | Workflow files | Planned | CI actions move to commit pins |
| DR-DIST-01 – DR-DIST-02 | Review | Release workflow | Verified | Public source and binaries |
| DR-MAINT-01 – DR-MAINT-04 | Review | Repository layout; test suites | Verified | Section 4 suites |
| DR-REUSE-01 – DR-REUSE-03 | Review | Shared projects | Verified | Runner calls `RecommendationCore` |
| DR-PORT-01 – DR-PORT-03 | Manual | Supported hosts and clients | Verified | Pi, macOS, Windows, iOS simulator |
| DR-COST-01 | Review | Deployment | Verified | Runs on owned hardware |
| DR-DEADLINE-01 | Review | — | Verified | No external deadline |
| DR-POC-01 | Manual | Deployment + evaluation runs | Verified | Daily use and reproduced tables |
| DR-CHANGE-01 – DR-CHANGE-02 | Review | Git history; release tags | Verified | Commits and tags |
| ML-MODEL-01 – ML-MODEL-04 | Unit tests + evaluation | `RecommendationCore` tests; `tools/evaluate/runner` | Verified | Offline and online tables; ablations |
| ML-DATA-01 – ML-DATA-04 | Unit tests + review | Evaluation split tests; `.gitignore` | Verified | Timestamp filters covered; datasets ignored |
| ML-GUARD-01 – ML-GUARD-05 | Unit tests | Server suite; reason tests | Verified | Centred cosine, mood and reason cases covered |
| ML-ETH-01 – ML-ETH-03 | Review | This document; evaluation README | Verified | Limitations documented |
| ML-HITL-01 – ML-HITL-03 | Manual | Admin UI | Verified | Jobs and update gating exercised |
| ML-LIFE-01 – ML-LIFE-03 | Manual | `run-online.sh` | Verified | Snapshot reuse and sensitivity runs |
| Track-level benchmark (MPD) | — | — | Planned | Next evaluation step |
| Code signing / App Store | — | — | Planned | Not configured |

## 5. Appendixes

### A. Repository Layout and Local Development

```
jesty-server/             API, domain, EF migrations, installer and update scripts
  scripts/install.sh      one-shot Linux installer
  scripts/update.sh       pull + rebuild + restart
  scripts/jesty-update.sh root-owned helper behind the admin update card
  tests/                  xUnit tests
jesty-ui/                 React UI shared by the browser and the desktop shell
jesty-desktop/            Tauri shell, window setup, updater, release packaging
jesty-ios/                SwiftUI client, generated with XcodeGen
jesty-android/            Kotlin + Jetpack Compose Android client
tools/evaluate/           offline and online evaluation for the recommender
.github/workflows/        CI (tests and builds) and release pipelines
```

Requirements: .NET 10 SDK, Node 22+, Docker Compose, Python 3 (with `numpy` for audio
analysis; the installer adds it) and FFmpeg for audio analysis.

```bash
# 1. databases
docker compose -f jesty-server/docker-compose.yml up -d --wait db mongo

# 2. secrets (never committed)
cp -n jesty-server/.env.example jesty-server/.env   # then replace the placeholders
set -a; source jesty-server/.env; set +a
export ConnectionStrings__Default="Host=localhost;Port=5432;Database=jesty;Username=jesty;Password=$POSTGRES_PASSWORD"

# 3. API on http://127.0.0.1:5080
dotnet run --project jesty-server/Jesty.Music.Api.csproj --urls http://127.0.0.1:5080

# 4. UI on http://localhost:5173
cd jesty-ui && npm ci && npm run dev
```

The first account created on an empty server becomes the admin; until then, create it from
the server itself or over an SSH tunnel (remote first-run setup is disabled). Server options
and the full API reference are in [`jesty-server/README.md`](jesty-server/README.md).

**Install on a server**

```bash
sudo ./jesty-server/scripts/install.sh
```

| Flag | Default | Purpose |
| --- | --- | --- |
| `--dir` | `/opt/jesty` | application directory |
| `--data` | `/var/lib/jesty` | data, cache and setup file |
| `--music` | `<data>/music` | audio folder |
| `--port` | `5080` | HTTP port |
| `--user` | `jesty` | service user |
| `--music-from` | — | copy an existing library in |
| `--env-file` | — | use an existing `.env` instead of generating one |
| `--tailscale` | off | also install Tailscale |
| `--repo` | GitHub URL | source repository to clone |
| `--branch` | `main` | branch to build |
| `--no-packages` | — | skip package installation |
| `--update` | — | rebuild and restart only; install nothing |

**Updating** — from the admin card (**Server update**) or over SSH:

```bash
cd ~/jesty/jesty-server && ./scripts/update.sh
```

**Clients**

```bash
cd jesty-desktop && npm run dev      # builds the UI bundle and opens the app
cd jesty-desktop && npm run build    # produces the installers
cd jesty-ios && xcodegen generate    # after adding or moving Swift files
open jesty-ios/Jesty.xcodeproj       # then run on a device or simulator
cd jesty-android && ./gradlew assembleDebug   # produces the debug APK
```

### B. API at a Glance

| Group | Endpoints |
| --- | --- |
| Auth | `POST /api/auth/login`, `/register`, `/refresh`, `/logout`, `GET /api/auth/registration` |
| Account | `GET /api/account/profile`, `PUT …/email`, `PUT …/password`, `PUT/DELETE /api/account/avatar`, `GET /api/account/avatar/{userId}` |
| Library | `GET /api/songs`, `POST /api/songs/scan`, `POST /api/songs/import`, `GET /api/songs/liked`, `GET /api/ratings`, `PUT/DELETE /api/songs/{id}/rating`, `GET /api/smart-playlists`, `GET /api/smart-playlists/{id}`, `GET /api/recap?year=` |
| Collection covers | `GET /api/collections/covers` (state), `GET/PUT/DELETE /api/collections/library/cover` (PUT/DELETE admin), `GET/PUT/DELETE /api/collections/liked/cover` (per listener) |
| Playback | `POST /api/songs/{id}/playback` (includes ReplayGain `gainDb`), `GET …/stream`, `POST …/played`, `POST …/listened` |
| Playlists | `GET/POST /api/playlists`, `GET/DELETE /api/playlists/{id}`, `…/visibility`, `…/songs/{songId}`, `…/members`, `…/cover` |
| Home | `GET /api/home?preset=&familiarity=&hideRecent=&likedArtistsOnly=&genre=&yearFrom=&yearTo=&energy=&valence=&refresh=` |
| Messages | `GET /api/messages/threads`, `GET /api/messages?withUserId=`, `POST /api/messages`, `POST /api/messages/read`, `GET /api/messages/unread`, `GET /api/messages/{id}/playlist`, `POST /api/messages/{id}/playlist/copy`, `GET /api/messages/{id}/playlist/cover` |
| Users | `GET /api/users/search?q=`, `GET /api/users/{id}/profile`, `GET /api/users/{id}/playlists/{playlistId}` (+ `/cover`), `POST …/copy` |
| Analysis | `GET /api/library/analysis` (status), `POST /api/library/analysis` (start, admin) |
| Genres | `GET /api/library/genres` (status), `POST /api/library/genres` (start, admin) |
| Recommendations | `POST /api/recommendations` (radio; optional `seedSongId` and Home `filters`), `GET/POST/DELETE /api/recommendations/blocked-artists`, `POST /api/recommendations/feedback` (`more` / `less`) |
| Notifications | `GET /api/notifications/releases`, `POST /api/notifications/devices`, `DELETE /api/notifications/devices/{token}` |
| Radio | `GET /api/radio/search?q=&country=&tag=`, `GET /api/radio/countries` |
| Presence | `POST /api/presence`, `GET /api/server/activity` |
| Devices | `GET /api/devices?clientId=`, `POST /api/devices/transfer` |
| Admin | `GET /api/server/stats`, `/logs`, `/logs/live`, `/settings`; `POST /api/server/console`; `GET/POST /api/server/update`; `GET /api/server/update/state`; `GET /api/setup/state`; `GET/PUT /api/setup/library` |
| Parties | `POST /api/parties`, `GET /api/parties/current`, `POST /api/parties/join`, `GET/DELETE /api/parties/{id}`, `PUT …/state`, `POST …/requests`, `…/requests/{requestId}/ack`, `…/commands`, `…/commands/{commandId}/ack` |
| Sync | `GET /api/sync/config`, `POST /api/sync/key/rotate`, `GET /api/sync/pairing`, `POST /api/sync/peers/pair`, `POST /api/sync/peers`, `DELETE /api/sync/peers/{id}`, `GET /api/sync/peers/{id}/plan`, `POST /api/sync/peers/{id}/run`, `GET /api/sync/status`, `POST /api/sync/cancel`, `GET /api/sync/shared-playlists`, `…/{id}`, `…/{id}/import`, `POST/DELETE …/{id}/dismiss` |
| Library extras | `GET /api/songs/{id}/lyrics`, `GET …/artwork`, `POST …/listened`, `GET /api/artists?name=`, `GET /api/library/root` |
| Admin extras | `GET/PUT /api/server/library-location`, `GET /api/server/connect`, `GET /api/server/connect/qr.png` |
| Ops | `GET /health` |

`/api/invites` handles invite codes, `/api/users/{id}/profile` and
`/api/users/{id}/playlists/{playlistId}` serve shared profiles and playlists, and
`/api/setup/*` covers network mode, restart and tunnel.

Offline downloads are a client feature. The desktop shell writes real files under the folder
chosen in Profile and serves them from the loopback-only `/__offline/*` routes; the iOS app
keeps playlists in its own Application Support folder scoped to the signed-in account. The
web build does not offer offline downloads, because Cache Storage is not durable enough to
promise them. Deleting or leaving a playlist also removes its downloaded copy on that device;
tracks still used by another downloaded playlist stay, and the iPhone downloads list can
remove any remaining copy on its own.

### C. Recommendation Scoring

```
score = 2·log(1 + artist) + 1.2·log(1 + album) + 1.5·log(1 + co-occurrence)
      + 2·log(1 + neighbours) + content
score *= 0.25 if played < 1 day ago, 0.6 if < 7 days, 0.9 otherwise, 1.15 if never played
pick  = score / (1 + 1.6 · how many songs the artist already has on the shelf)
```

The Home shelf keeps at most one track per artist and per album, so a prolific act or a
single album cannot fill it. Roughly a third of it is pure exploration: never-played tracks by
artists with at most one play, scored only on sound (30-day profile), genre family and playlist
co-occurrence. The radio applies the same idea once every four picks, and its explore pick also
adds similarity to the station's seed track (sound and genre family) so discovery does not break
the vibe. Both use seeded Gumbel-Top-K sampling from the strongest candidates, so the order
rotates every three hours on Home and once per station on radio while the best picks still win
most of the time; with no seed the ranking is fully deterministic, which keeps `tools/evaluate`
reproducible. A track the Home shelf shows twice in 72 hours without a play cools down to ×0.55
for a few days instead of being repeated until the listener presses Not for me; the cooldown
also applies to its explore picks.

Content similarity is an adjusted cosine: the track's audio vector (`energy`, `valence`,
`danceability`, `brightness`, `acousticness` and tempo folded to 0..1) and the listener's
affinity-weighted average are centred on the library mean; tempo is skipped when BPM is
missing and the result is clamped to `max(0, cos)`. Audio is blended 75/25 with genre and
only joins the score above `0.35`; its weight is `w(n) = 1.0 + 2.5·e^(−n/15)` for `n`
affinity songs. Genre and audio come from Fetch metadata (Deezer) and `analyze-audio.py`.

| Signal | Weight | Notes |
| --- | --- | --- |
| Liked song | `3` | explicit |
| In one of the user's own playlists | `1.5` | explicit-ish |
| Play | `0.5^(age in days / 30)` | 30-day half-life |

With no history the shelf starts from the newest music but spreads picks across centred sound
profiles and distinct genres, so a fresh library samples several kinds of music instead of ten
tracks from one album.

### D. Evaluation

Offline experiments live in [`tools/evaluate`](tools/evaluate/README.md) and use only the
Python standard library.

```bash
cd tools/evaluate
./download-datasets.sh
python3 run_offline.py --k 10
python3 -m unittest discover -s tests -t .
```

**Protocol.** Seeded per-user holdout: a seeded random 20% of each user's artists is held out,
users with fewer than five interactions are dropped. The Last.fm set has no timestamps, so a
temporal split is impossible there; the server's own log does carry timestamps and is used for
the online evaluation. Metrics are recall@k, NDCG@k, MAP@k, catalogue coverage and novelty.

**Dataset.** `hetrec2011-lastfm-2k` — 1,892 users, 17,632 artists, 92,834 user-artist pairs.
It is artist-level, which is why track-level playlist work is planned against the Million
Playlist Dataset next.

**Result (5 seeds, 20% test + 10% validation, k = 10):**

```sh
python3 run_sweep.py --seeds 1,2,3,4,5 --k 10
```

| model | recall@10 | NDCG@10 | MAP@10 | coverage | novelty |
| --- | ---: | ---: | ---: | ---: | ---: |
| random | 0.0007 ± 0.0003 | 0.0007 ± 0.0002 | 0.0002 ± 0.0001 | 0.733 | 10.02 |
| popularity | 0.0763 ± 0.0019 | 0.0825 ± 0.0015 | 0.0362 ± 0.0013 | 0.002 | 2.61 |
| item-kNN | 0.1668 ± 0.0010 | 0.1971 ± 0.0011 | 0.1041 ± 0.0010 | 0.277 | 5.73 |
| user-kNN | 0.1816 ± 0.0011 | 0.2094 ± 0.0015 | 0.1092 ± 0.0012 | 0.039 | 3.69 |
| content (tags) | 0.1142 ± 0.0021 | 0.1233 ± 0.0016 | 0.0547 ± 0.0015 | 0.164 | 6.72 |
| **hybrid (α = 0.5)** | **0.1914 ± 0.0024** | **0.2210 ± 0.0016** | **0.1161 ± 0.0010** | 0.188 | 5.28 |

The hybrid blends the normalised item-kNN score with the tag-content cosine. It has the best
accuracy while covering about 4.8× more of the catalogue than user-kNN (0.188 vs 0.039). The
alpha is tuned on validation only, per seed. The tag model is built on each seed's training
catalogue (so test-only artists cannot influence IDF), a synthetic listener's source-listener
tags are removed when scoring it, and validation items are masked out of the test candidates.
This harness is a strategy study on a public, artist-level dataset, not a measurement of the
server; the deployed scorer is the same idea re-implemented over plays, likes, playlists and
audio/genre features.

**Cold start.** 500 synthetic listeners per profile size, recall@10 (mean ± std across 5 seeds):

| profile size | popularity | item-kNN | user-kNN | content | hybrid |
| --- | ---: | ---: | ---: | ---: | ---: |
| 6 artists | 0.0806 ± 0.0237 | 0.0180 ± 0.0126 | 0.0347 ± 0.0106 | 0.1329 ± 0.0255 | 0.1314 ± 0.0247 |
| 12 artists | 0.0758 ± 0.0183 | 0.0348 ± 0.0059 | 0.0958 ± 0.0168 | 0.1314 ± 0.0173 | 0.1268 ± 0.0203 |
| 20 artists | 0.0752 ± 0.0092 | 0.0513 ± 0.0047 | 0.1183 ± 0.0101 | 0.1280 ± 0.0094 | 0.1404 ± 0.0077 |

**Online evaluation (the deployed model).**

```sh
./tools/evaluate/run-online.sh                  # snapshot + every ablation, .md and .csv
./tools/evaluate/run-online.sh --refresh        # take a new snapshot first
./tools/evaluate/run-online.sh --measure both   # discovery + "all" sensitivity
```

The script exports `tools/evaluate/results/snapshot.json` once, reuses it so the numbers do not
drift, and writes `online.md` plus `online.csv` (one row per variant and user, with mean and
standard deviation).

- **No leakage**: `RecommendationCore.Rank` filters `PlayedAt`, `LikedAt`, `PlaylistSongs.AddedAt`,
  `RecommendationFeedback.CreatedAt` and `Songs.IndexedAt` to the cutoff, and the runner ranks
  one tick before the test session starts.
- **Target**: `Completed == true` by default; `--target any` reports the `Skipped != true`
  sensitivity (which includes plays with no outcome). `--measure discovery` (default) drops
  songs the shelf was not allowed to recommend (already liked, or marked "less") from the
  target; `--measure all` keeps every play.
- **Ablations**: `--ablation content|recency|diversity` switches one part off without touching
  production; `--ablation all` reports the full model and each ablation in one run;
  `--content-mode discovery` adds content only to tracks no collaborative signal reached.
- **Reproducible**: `--export snapshot.json` freezes the exact tables and exits;
  `--input snapshot.json` reruns the same numbers later. The runner only reads, inside a
  `REPEATABLE READ, READ ONLY` transaction.
- **Sessions**: rows with `SessionId` group by it; older rows without one fall back to the
  30-minute inactivity gap.
- **Engagement**: the snapshot exports `ListenedSeconds`, `DurationSeconds`, `Completed` and
  `Skipped`, and the scorer weighs every play by them (a quick skip lowers affinity, a full
  listen counts most). Runs made before this change treated every play as a full positive, so
  their numbers are not directly comparable with the current report.

Limitations to state alongside the numbers: `Song.Genre`/`Album` are current values,
`RecommendationFeedback` upserts and overwrites `CreatedAt`, and the `songs` table has no
tombstones, so the historical catalogue is reconstructed from the songs still present.

### E. Screens

![Jesty home screen with personalized shelves and the reason under every suggestion](docs/images/home.jpg)

| Shared playlist | Now playing: lyrics and the queue |
| --- | --- |
| ![A playlist with its members and the now-playing bar](docs/images/playlist.jpg) | ![The now-playing view with synced lyrics and a reorderable queue](docs/images/music-queue.jpg) |

![Library with the listening-now panel showing another listener](docs/images/listening-now.jpg)

### F. Testing Commands

| Suite | Command |
| --- | --- |
| Server | `dotnet test jesty-server/tests/Jesty.Local.Tests/Jesty.Local.Tests.csproj` |
| UI | `cd jesty-ui && npm test` |
| UI types and lint | `npx tsc -b` and `npx oxlint` |
| UI build | `npm run build` (in `jesty-ui`) |
| Audio analyser | `cd jesty-server && python3 -m unittest tests.test_analyze_audio` |
| Evaluation | `cd tools/evaluate && python3 -m unittest discover -s tests -t .` |
| Desktop shell | `cargo check --manifest-path jesty-desktop/src-tauri/Cargo.toml` |

### G. Releases

| Tag | Workflow | What it publishes |
| --- | --- | --- |
| `v*` (e.g. `v1.0.0`) | [`.github/workflows/release.yml`](.github/workflows/release.yml) | Every platform, plus `latest.json` (desktop updater) and `altstore-source.json` (iOS), as assets on a release in this repository |

The all-platform release builds and packages:

| Platform | Assets |
| --- | --- |
| Server | Self-contained .NET 10 builds for `linux-x64`, `linux-arm64`, `osx-x64`, `osx-arm64` and `win-x64` (tar.gz, zip on Windows) |
| Web UI | Static React bundle (`tar.gz` and `zip`) |
| Desktop | macOS `.dmg` (Apple Silicon + Intel), Windows NSIS/MSI, Linux `.deb` and `.AppImage` |
| iOS | Unsigned device `.ipa` and a Simulator `.app` zip |
| Android | Signed `.apk` (release keystore secrets when configured) |
| iOS update source | `altstore-source.json` for AltStore / SideStore |

```bash
git tag v1.0.0
git push origin v1.0.0
```

Android users can update from Profile → Updates inside the app (one system
confirmation tap) or with Obtainium against the GitHub Releases page; iOS users
without an App Store account add the stable AltStore/SideStore source
`https://github.com/davidfilimon/jesty-public/releases/latest/download/altstore-source.json`.

The release workflow can also be started from the Actions tab with an existing tag as input.
The desktop job writes `latest.json` in the same release for the in-app updater, so a single
`v*` tag updates Desktop, Android and iOS at once. The iOS builds are unsigned: re-sign the
`.ipa` with your own certificate (AltStore, Sideloadly or Xcode) before installing it on a
device. The Simulator zip runs as-is.

Code signing is optional and not configured in this repository: the release workflow reads
the Apple and Windows signing secrets/variables, the Tauri updater key
(`TAURI_SIGNING_PRIVATE_KEY`) and the Android keystore secrets
(`ANDROID_KEYSTORE_BASE64`, `ANDROID_KEYSTORE_PASSWORD`, `ANDROID_KEY_ALIAS`,
`ANDROID_KEY_PASSWORD`) when present and skips that signing or the updater manifest
otherwise. Without a stable Android keystore each APK is signed with a different debug key
and cannot update the previous install; without the updater key no `latest.json` is
written. Without the Apple/Windows certificates macOS builds are unsigned (Gatekeeper needs
*right-click → Open* the first time) and Windows builds rely on SmartScreen's *More info →
Run anyway*.

## License

GNU Affero General Public License v3.0 (AGPL-3.0) — see [`LICENSE`](LICENSE).
Copyright (C) 2026 Filimon David.

Jesty is free and open-source software: you can use, study, modify and redistribute it
under the terms of the GNU AGPLv3. Anyone who runs a modified version as a network
service must make the corresponding source code available under the same license.

