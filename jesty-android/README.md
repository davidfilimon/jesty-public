# Jesty Android

Native Android client for a Jesty server, built with Kotlin and Jetpack Compose.
It mirrors the iOS client's structure and dark theme: bottom tabs (Home, Library,
Playlists, Radio, Profile), a persistent player bar, a full now-playing sheet
with the queue, and the same API.

## Features

- Sign in with the server address, username and password; create an account with
  an optional invite code.
- Home recommendations with reasons and recently played songs.
- Library search with cover art, like, 1–5 star rating, play next and add to queue.
- Your playlists and the computed smart playlists (Recently added, Recently
  played, On repeat, Forgotten favourites, Top rated, Never played), with Play
  and Shuffle. Create playlists and add songs to them from the song menu.
- Internet radio search from the Radio Browser directory, streamed directly.
- Year in review from the listening log (totals, monthly plays, top songs,
  artists and genres).
- Playback with Media3 ExoPlayer: queue, shuffle, seek, next/previous, automatic
  radio continuation when a queue ends, and play logging.
- ReplayGain-style loudness normalisation from the analysed `gainDb` and a
  crossfade fade-out/fade-in (0–12 seconds), both in Profile → Playback.

## Build

Requirements: JDK 17 and the Android SDK (`platforms;android-35` and
`build-tools;35.0.0`), with `ANDROID_HOME` pointing at it.

```bash
cd jesty-android
./gradlew assembleDebug
```

The APK is written to `app/build/outputs/apk/debug/app-debug.apk`.

On an emulator the default server address is `http://10.0.2.2:5080`, which
reaches the host machine. On a phone enter the server's LAN or tunnel address.

## Layout

```
app/src/main/java/com/jesty/android/
  MainActivity.kt        Compose entry point
  JestyViewModel.kt      Session, library, home, playlists, ratings and settings
  PlayerController.kt    ExoPlayer queue, playback logging, loudness and crossfade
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
- Every push builds the debug APK in CI (`.github/workflows/ci.yml`); the release
  workflow attaches a debug-signed APK to each release.
