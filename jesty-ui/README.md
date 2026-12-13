# Jesty UI

A local music-library interface for the Jesty server. It includes local account
sign-in/registration, searchable and paginated song browsing, and persisted
light/dark themes. Songs can be uploaded from local files; embedded cover art
is shown in the library and player. Songs can be permanently deleted after
confirming; empty album directories are removed automatically. Original audio
stays on the server until explicitly deleted. The library scans for external
file changes on startup, when you return to the tab, and when you press Refresh.

Songs play in a bottom player with seek and volume controls. Shuffle reorders
the upcoming queue, and clicking the current track opens a "Now playing" panel
with the album art and the full queue, where songs can be reordered by dragging
or with the move buttons. In a listening party a guest reorders through the
host, so everyone keeps the same order; the guest can still move rows, just not
remove or replace them. The prefetch window warms the party queue as well.

Track rows in the library, a playlist, an album and Similar songs can be
swiped with the mouse or a touchpad: right adds the track to the end of the
queue (green), left plays it next (violet). Only a clearly horizontal drag
moves the row, and it never fires the row's double-click to play.

## Run locally

1. Start PostgreSQL and the API as described in `../jesty-server/README.md`.
2. From this directory, install dependencies and start the UI:

   ```bash
   npm install
   npm run dev
   ```

3. Open the local URL printed by Vite (normally `http://localhost:5173`).
4. Create an account on first use, then sign in. The UI stores the session in
   localStorage so it survives a restart, refreshes access tokens just before
   they expire, and only signs out when you do.

The song list shows 30 tracks per page. Repeated titles remain separate and
are distinguished by artist, album, folder, and file format; search covers the
entire collection, not only the current page.

The development server proxies `/api` requests to
`http://127.0.0.1:5080`. Override this with `JESTY_SERVER_URL` if the API runs
elsewhere by copying `.env.example` to `.env` and changing the server URL.
The API enables authentication by default (`Authentication:Enabled=true`), so
sign in with an account created on that server. The UI still works against a
server started with `Authentication__Enabled=false`, but then there is no
per-user isolation. The UI uses system fonts and makes no external asset requests.

Recent additions: the Friends bar opens private conversations (the QuickChat
sheet), and a **Send to a friend** dialog sends the same song, artist, album or
playlist card to several friends at once (one request per recipient). Artists
can be blocked from Home and radio recommendations, and the bell lists playlists
offered by a synced server, with an **Add** action that copies one into the
listener's library.

## Checks

```bash
npm run lint
npm test
npm run build
```
