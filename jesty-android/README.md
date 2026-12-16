# Jesty Android

Native Android client for a Jesty server, built with Kotlin and Jetpack Compose.
It mirrors the iOS client's structure and dark theme: bottom tabs (Home, Library,
Playlists, Radio, Profile), a persistent player bar, a full now-playing sheet
with the queue, and the same API.

## Features

- Sign in with the server address, username and password; create an account with
  an optional invite code.
- Home recommendations with reasons, presets/filters (familiarity, genre, year,
  mood), album shelf, community picks and recently played songs.
- Library search across songs and accounts, liked-only view, sorting by title,
  artist, album or date added, cover art, like, 1–5 star rating, play next, add
  to queue and admin song deletion. Song rows support long-press actions, swipe
  for play next / add to queue with haptic feedback, and pull-to-refresh on the
  main screens.
- Artist pages, album sheets, similar-song lists and More like this / Not for me
  feedback; playlists with members, visibility, cover upload, add/remove songs,
  plus import/export of M3U, PLS, CSV, JSON and plain-text playlist files.
- Your playlists and the computed smart playlists (Recently added, Recently
  played, On repeat, Forgotten favourites, Top rated, Never played), with Play
  and Shuffle. Create playlists and add songs to them from the song menu.
- Internet radio search from the Radio Browser directory, streamed directly.
- Year in review from the listening log (totals, monthly plays, top songs,
  artists and genres).
- Playback with Media3 ExoPlayer in a `MediaSessionService`: queue, shuffle,
  seek, next/previous, automatic radio continuation when a queue ends, play
  logging, background audio and lock-screen / Bluetooth media controls.
- ReplayGain-style loudness normalisation from the analysed `gainDb` and a
  crossfade fade-out/fade-in (0–12 seconds), both in Profile → Playback.
- **Synced lyrics**, **offline playlist downloads** with an offline library
  fallback, and **shared playlists** offered by a synced server.
- **Friends and Messages**, including sending song, artist, album and playlist
  cards to friends, plus **listening parties** with a shared queue and guest
  transport controls.
- **Offline sync**: downloaded playlists refresh when the library changes, and
  play/listened writes made offline are queued and replayed when the server is
  reachable again.
- **Presence and playback devices**: the account's devices move playback between
  each other and pause the previous one; signed-in sessions can be revoked from
  Profile.
- **New releases bell**, ListenBrainz scrobbling, avatar and profile details,
  and QR pairing (`jesty://connect`) with the camera scanner plus admin cards for
  server updates, library folder, metadata lookup, audio analysis, invites,
  accounts and required invite codes.
- **iOS-like sheets, gestures and sharing**: Now Playing, Lyrics, Artist and
  Album open as drag-dismissible bottom sheets; the queue can be reordered by
  dragging its handle; songs, artists, albums and playlists use the Android share
  sheet (playlists travel as portable playlist files).
- **In-app updates** from GitHub Releases: Profile → Updates checks
  `releases/latest`, downloads the `.apk`, asks once for "Install unknown apps"
  and hands it to the system installer (1 tap to confirm). Obtainium can track
  the same GitHub Releases page without any extra code.

## Build

Requirements: JDK 17 and the Android SDK (`platforms;android-35` and
`build-tools;35.0.0`), with `ANDROID_HOME` pointing at it.

```bash
cd jesty-android
./gradlew assembleDebug
```

The APK is written to `app/build/outputs/apk/debug/app-debug.apk`.

For a release build (version and signing come from the environment):

```bash
JESTY_VERSION_NAME=1.2.0 JESTY_VERSION_CODE=10200 ./gradlew assembleRelease
```

The release workflow signs the APK with the keystore from these optional
GitHub secrets (when unset it falls back to the debug signing key, which is
fine for testing but cannot update an older install reliably):

- `ANDROID_KEYSTORE_BASE64` — base64 of the `.jks` file
- `ANDROID_KEYSTORE_PASSWORD`
- `ANDROID_KEY_ALIAS`
- `ANDROID_KEY_PASSWORD`

Keep the same keystore for every release so the in-app updater and Obtainium
can install the new APK over the old one without losing data.

On an emulator the default server address is `http://10.0.2.2:5080`, which
reaches the host machine. On a phone enter the server's LAN or tunnel address.

## Layout

```
app/src/main/java/com/jesty/android/
  MainActivity.kt        Compose entry point and `jesty://connect` deep link
  JestyViewModel.kt      Session, library, home, playlists, social and settings
  PlayerController.kt    ExoPlayer queue, Up Next tuner, playback logging, loudness, crossfade
  PlaybackService.kt     MediaSessionService, media session and lock-screen controls
  DiscoveryScreens.kt    Artist, album, similar songs, home filters, playlist members/add songs
  AdminSections.kt       Import songs, library folder, metadata, analysis, invites, accounts
  PlaylistImport.kt      M3U/PLS/CSV/JSON playlist file parsing, matching and export
  PendingPlays.kt        Offline play/listened queue replayed when the server returns
  PlaybackBridge.kt      Routes system next/previous to the queue owner
  Updates.kt             GitHub Releases check and in-app APK updater
  OfflineStore.kt        Downloaded playlists and offline library storage
  PartyController.kt     Listening parties: host publishing, guest follow, commands
  Lyrics.kt              LRC parser and synced lyrics viewer
  SocialScreens.kt       Friends, messages, send-to-friend, releases, parties,
                         shared playlists
  ProfileExtras.kt       Downloads, devices, sessions, scrobbling and admin cards
  ParityModels.kt        Contracts for the iOS-parity features
  ApiClient.kt           OkHttp + kotlinx.serialization client with refresh on 401
  Models.kt              Serializable models matching the API contracts
  Screens.kt             Login, Home, Library, Playlists, Radio, Profile, Recap
  Ui.kt                  Shared rows, artwork, player bar and now-playing sheet
  Theme.kt               Palette matching the iOS client
```

## Notes

- Audio uses the song-scoped ticket from `POST /api/songs/{id}/playback` as a
  `?ticket=` query parameter. Cleartext HTTP is allowed for local servers
  (`android:usesCleartextTraffic="true"`); use HTTPS when the server has a
  certificate.
- The session is stored in app-private SharedPreferences and the refresh token is
  rotated automatically when a request returns 401.
- Every push builds the debug APK and runs the unit tests in CI
  (`.github/workflows/ci.yml`); the release workflow attaches a release APK signed with
  the configured keystore (it falls back to the debug key only when the signing secrets
  are missing).
