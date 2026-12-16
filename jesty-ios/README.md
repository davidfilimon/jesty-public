# Jesty iOS

Native SwiftUI client for a Jesty server. Works in the iOS Simulator from Xcode.

## Requirements

- Xcode (installed in `/Applications/Xcode.app`)
- A running Jesty server (locally `http://127.0.0.1:5080`, or the Pi's LAN address)
- [XcodeGen](https://github.com/yonaskolb/XcodeGen): `brew install xcodegen`
  (or `gem install xcodegen`)

Accept the Xcode license and point the tools at the app (one time):

```sh
sudo xcodebuild -license accept
sudo xcode-select -s /Applications/Xcode.app/Contents/Developer
```

## Run

```sh
open Jesty.xcodeproj
```

Pick an iPhone simulator and press Run. Enter the server address, username and
password. The session is stored in the Keychain, so the app stays signed in.

## Project layout

```
Jesty/
  JestyApp.swift          App entry point
  Models.swift            Codable models matching the API contracts
  API/
    JestyAPI.swift        Async URLSession client (auth, songs, playlists, playback, lyrics)
    Keychain.swift        Token storage
  State/
    Session.swift         Server address + tokens, refresh on 401
    LibraryStore.swift    Songs and playlists
    PlayerModel.swift     AVPlayer streaming, queue, lock-screen controls
    PlaybackCache.swift   Rolling audio cache around the queue window
    ArtworkStore.swift    Cover art cache (thumbnails)
  Theme/Theme.swift       App palette (#121214 / #FA243C / #F5F5F7)
  Lyrics/                 LRC parser + synced lyrics view
  Views/                  Login, library, playlists, radio, player
Support/Info.plist        Generated from project.yml (ATS, background audio)
```

The Xcode project is generated with [XcodeGen](https://github.com/yonaskolb/XcodeGen)
from `project.yml`. After changing the manifest run:

```sh
xcodegen generate
```

On a physical device, pick your own team in Xcode's Signing & Capabilities (or
add `DEVELOPMENT_TEAM` in `project.yml`) before running. The simulator needs no
team.

## Updates

iOS apps cannot install an `.ipa` over themselves. Every release attaches an
`altstore-source.json` asset, so AltStore / SideStore users can add this stable
source URL once:

```
https://github.com/davidfilimon/jesty-public/releases/latest/download/altstore-source.json
```

New tags then appear in SideStore/AltStore with an Update button. The app also
runs a discreet version check against GitHub Releases and shows a small banner
("Jesty <version> is available") linking to the release page.

## Notes

- The app allows plain HTTP to a local server (`NSAllowsLocalNetworking`) and
  media loads over HTTP (`NSAllowsArbitraryLoadsForMedia`); it does not enable
  `NSAllowsArbitraryLoads`. Serve over HTTPS once the server has a certificate.
- Background playback is enabled (`UIBackgroundModes: audio`) and the lock screen
  uses `MPNowPlayingInfoCenter` with play/pause/next/previous commands.
- Playback uses the song-scoped ticket from `POST /api/songs/{id}/playback` as a
  `?ticket=` query parameter, so `AVPlayer` does not depend on cookies.
- While something plays, the next six tracks and the previous two are downloaded
  to a bounded Cache directory, so skips start from disk. The window follows the
  active queue, so the Home filters and the Up Next tuner (All, Similar, Familiar,
  Discover) decide what is prefetched; anything outside the nine-file
  window is removed, and the cache is cleared when the account signs out. The same
  window warms the covers (the small ones for lists and the player bar, the large
  lock-screen crop for the next two tracks), so artwork is painted as a track starts.
- The now-playing clock follows the player itself: while a track is still fetching
  or buffering the lock screen stays paused instead of counting ahead of the app.
- Track rows in the Library, a playlist, an album, Home's lists and Similar songs
  can be swiped: right adds the track to the end of the queue (green), left plays
  it next (violet). Both are also in the long-press menu, and a swipe never uses
  the red accent because neither action destroys anything.
- Internet radio uses `GET /api/radio/search` and `/api/radio/countries` and
  streams the station's own URL directly. Nothing is added to the library;
  presence reports the station name instead of a song id, and the now-playing
  panel marks the stream as live.
- Playlist details let a member leave a shared playlist
  (`DELETE /api/playlists/{id}/membership`) and let the owner switch it between
  public and private (`PUT /api/playlists/{id}/visibility`). Album cards on Home
  open a sheet with the cover, reason, Play/Shuffle and the full track list.
- Library, Home and playlist searches show the first 20 matches; the caption asks
  you to refine the query to see more. This keeps typing instant on a large
  collection instead of filtering and rendering every match on each keystroke.
- **Friends and Messages**: a conversation sheet plus a **Send to a friend**
  sheet for songs, artists, albums and playlists.
- Artist blocking is on the artist sheet (`/api/recommendations/blocked-artists`),
  next to Play, Shuffle and Share.
- Shared playlists from a synced server, release/message push notifications, and
  QR pairing (`jesty://connect`) with the camera scanner.
- **AirPlay**: the now-playing sheet has the system route picker
  (`AVRoutePickerView`), so playback can be sent to AirPlay speakers or an Apple
  TV. The audio session already uses the `.playback` category, which allows
  AirPlay while keeping background audio.
- **CarPlay**: the app declares the CarPlay audio scene in `Support/Info.plist`
  and `CarPlaySceneDelegate` serves Library and Playlists tabs, with selecting
  songs and playlist entries driving the same `PlayerModel` and the system
  Now Playing screen. The `com.apple.developer.carplay-audio` entitlement is
  **intentionally not enabled by default** in `Support/Jesty.entitlements`, so
  the app still installs on a physical iPhone with a free Apple account. The
  CarPlay code compiles either way; when Apple approves CarPlay for your
  Developer team, copy the key from `Support/Jesty-CarPlay.entitlements` into
  `Support/Jesty.entitlements` (or point `entitlements` in `project.yml` at
  that file) and run `xcodegen generate`.
