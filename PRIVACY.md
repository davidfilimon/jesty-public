# Privacy Policy

*Last updated: 2026-12-20*

Jesty is self-hosted, open-source software. The project author does **not** operate a
central Jesty server, does **not** collect personal data, and does **not** include
analytics, advertising, crash reporting, or usage telemetry in the server or any client
(Web, Desktop, iOS, or Android).

## Data stored on your server and devices

All personal and library data stays on hardware controlled by the server operator and on
the listener's own devices:

- **Server (PostgreSQL, MongoDB, local disk):** accounts (username, email address,
  PBKDF2 password hash, optional avatar), indexed audio metadata, playlists, likes,
  ratings, listening history, direct messages, sync configuration, and request/application
  logs (automatically expired according to `Mongo:RetentionDays`).
- **Clients (local device storage):** the server address you choose, authentication
  tokens (iOS Keychain, Android app-private SharedPreferences, browser/desktop
  `localStorage`), playback/artwork caches, and playlists you explicitly download for
  offline listening.

## External network requests

Depending on the features enabled, Jesty makes direct requests to the following external
services:

| Service | Initiated by | Purpose | Data sent |
| --- | --- | --- | --- |
| **GitHub Releases** (`api.github.com`, `github.com`) | Desktop, iOS, Android | Check for newer releases; download signed desktop updates (`latest.json`) or the Android APK when confirmed by the user | Standard HTTP request (IP address, user agent); no account or listening data |
| **Deezer** (`api.deezer.com`, `*.dzcdn.net`) | Server (and clients loading external album covers) | Optional genre/album metadata lookup, artist pages, album artwork, and daily new-release checks | Track title, artist, and album names; no user identifiers |
| **LRCLIB** (`lrclib.net`) | Server | Fetch synced lyrics for a track | Track title, artist, album, and duration |
| **Radio Browser** (`all.api.radio-browser.info`) | Server | Search public internet radio stations when requested | Search query / country / tag filter; playback streams directly from the chosen radio station |
| **ListenBrainz** (`api.listenbrainz.org`) | Server (opt-in) | Scrobble plays only when a listener saves their own ListenBrainz token | Track metadata, play timestamp, and the user's ListenBrainz token |
| **Apple Push Notification service (APNs)** | Server (opt-in) | Deliver iOS notifications only when the server operator configures an Apple APNs key | Device push token and notification text |
| **Cloudflare Tunnel / Tailscale** | Server (opt-in) | Remote access only if enabled by the server operator | Traffic routed through the tunnel configured by the operator |
| **Discord desktop client (local IPC)** | Desktop (only when **Show what I'm listening to on Discord** is enabled) | Show the currently playing track as Discord Rich Presence | Track title, artist, album, album cover URL, playback position and duration; Discord may fetch the cover and display this status to your Discord friends |

## Device permissions

- **Camera (iOS and Android):** used only when you choose to scan a server pairing QR code
  (`jesty://connect`). No images or video are saved or transmitted.
- **Local network:** used to discover and connect to a Jesty server on your LAN.
- **Install unknown apps (Android):** requested only if you choose to install an update
  APK from **Profile → Updates**.

## Server operators

Each Jesty server is run independently. If you create an account on a server operated by
someone else, that server's operator is responsible for how data on that server is stored,
backed up, and deleted.

## Contact

Questions or privacy concerns can be raised through the repository on GitHub:

<https://github.com/davidfilimon/jesty-public/issues>

For security issues, see [`SECURITY.md`](SECURITY.md).
