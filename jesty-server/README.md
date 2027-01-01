# Jesty Local Music Server

A small, local-only .NET API for indexing audio files already stored on this
computer. PostgreSQL stores song metadata and the absolute path to each
original file; audio is never uploaded or modified. The API also ships a
browser admin panel for running the server on a Raspberry Pi or another
self-hosted box, including LAN, public IPv4, Cloudflare and Tailscale setups.

## Docker all-in-one

From the repository root, `scripts/docker-setup.sh` starts this server together
with PostgreSQL and MongoDB (or create `.env` with `POSTGRES_PASSWORD`,
`JWT_SIGNING_KEY` and `WATCHTOWER_TOKEN` first and run `docker compose up -d`),
with the Web UI built in and served at
`http://localhost:5080` (admin panel at `/admin/`). Put audio in `./music`, then
open the page and create the first account. The image is published as
`ghcr.io/davidfilimon/jesty-public` by
[`.github/workflows/docker.yml`](../.github/workflows/docker.yml), where `latest`
follows stable `v*` releases and `main` follows the main branch; the root
[`README.md`](../README.md) has the short version.

Docker images carry their version and commit (`JESTY_BUILD_VERSION`,
`JESTY_BUILD_SHA`, `JESTY_BUILD_CHANNEL`). The admin **Server update** card
compares them with GitHub (`releases/latest` for `:latest`, the `main` commit
for `:main`) and, when you press update, calls the internal `watchtower`
service from `docker-compose.yml` over the Compose network. Watchtower pulls
the same image tag and recreates only the labelled app container; Postgres,
MongoDB, volumes and music are untouched, and the app container never sees
`docker.sock`. `WATCHTOWER_TOKEN` (and `POSTGRES_PASSWORD`) are required in
`.env`; `scripts/docker-setup.sh` generates random values for both. On the `main` channel the new commit can appear on
GitHub a couple of minutes before the Docker image finishes building; if you
click update during that window, retry once the image workflow completes.

## Run locally

Requirements: .NET 10 SDK, Docker Compose, and Python 3 with pip for the
optional audio analysis. FFmpeg is used by that analyser and must be on `PATH`;
the installer installs it. The included helpers support 64-bit Linux ARM,
including Raspberry Pi OS 64-bit.
Run the following commands from the `jesty-server/` directory.
If `.env` does not exist yet, create it once with `cp -n .env.example .env`,
then replace the example values. Do not copy the example over an existing
`.env`; that would replace its secrets.

```bash
set -a
source .env
set +a
export ConnectionStrings__Default="Host=localhost;Port=5432;Database=jesty;Username=jesty;Password=$POSTGRES_PASSWORD"
docker compose up -d --wait db mongo
dotnet run --urls http://127.0.0.1:5080
```

Keep the API process running. Create `jesty-server/music` (or point
`Music__Root` at your library) and add audio files; the folder is gitignored and
is not created automatically. Sign in as the first (admin) account and start a
scan with its bearer token:

```bash
curl -X POST http://127.0.0.1:5080/api/songs/scan \
  -H 'Authorization: Bearer <admin-access-token>'
```

A scan is admin-only; any signed-in user can upload files.
The `.env` file contains local database and JWT secrets and is excluded from
Git; only the placeholder `.env.example` is tracked.

From the repository root, start the databases with
`docker compose -f jesty-server/docker-compose.yml up -d --wait db mongo`, load
`jesty-server/.env` with `set -a; source jesty-server/.env; set +a`, export
`ConnectionStrings__Default` as shown above, and run
`dotnet run --project jesty-server/Jesty.Music.Api.csproj --urls http://127.0.0.1:5080`.

Authentication is **on by default** (`Authentication:Enabled`). Provide a secret
of at least 32 bytes with `Jwt__SigningKey` before starting the API and keep it
outside source control.

### Install on a server

`scripts/install.sh` is the only setup script. It works on Debian/Ubuntu,
Fedora, Arch and Raspberry Pi OS (64-bit): it installs Docker + Compose, the
.NET 10 SDK, ffmpeg, Python 3 and optionally Tailscale, publishes the
API, starts PostgreSQL/MongoDB and registers a `jesty.service` systemd unit
(dedicated `jesty` user, `Restart=always`).

```bash
git clone https://github.com/davidfilimon/jesty-public.git
cd jesty-public/jesty-server
sudo ./scripts/install.sh --music-from /path/to/music
```

Useful options: `--dir` (default `/opt/jesty`), `--data` (default
`/var/lib/jesty`), `--music`, `--user`, `--port` (default `5080`),
`--env-file` (reuse an existing `.env`), `--tailscale`, `--repo`, `--branch`,
`--auto-update` / `--no-auto-update` and `--no-packages`. Without `--env-file`
the installer generates `POSTGRES_PASSWORD` and `Jwt__SigningKey` automatically.
With `--auto-update` the installer enables `jesty-update.timer`, which runs the
same verified pull-and-rebuild once a day (around 04:00 with up to an hour of
jitter).

The first run seeds LAN mode on port 5080. Until the first account exists, only
the server itself may create it: open `http://127.0.0.1:5080/` on the machine, or
tunnel the port over SSH (`ssh -L 5080:127.0.0.1:5080 <user>@<server>`) and open
`http://127.0.0.1:5080/` locally. Remote first-run setup is disabled so whoever
reaches a fresh server first cannot claim the admin role; set
`Setup__AllowRemoteFirstAdmin=true` only on a trusted network if you really need
it. The first-run screen also lets you choose the music folder before creating
the account, so a Pi can point at an external SSD (for example
`/mnt/ssd/music`) instead of the SD card; the folder is created if it is missing
and existing files are never moved. After signing in, pick the tunnel in
**Setup**. Music lives in `/var/lib/jesty/music` by default; copy files there and
run `scan` in the admin console or `POST /api/songs/scan`.

If the server cannot clone from GitHub, copy the source and music from your
machine first, then run the installer on the server:

```bash
# Replace <user> and <server> with the SSH account and host of the Pi.
rsync -azh --exclude bin --exclude obj --exclude .git \
  jesty-server/ <user>@<server>:~/jesty-public/jesty-server/
# Point --music-from at a folder you keep your audio in; it is not part of the repo.
rsync -azh ./local-music/ <user>@<server>:~/jesty-public/jesty-server/local-music/
ssh <user>@<server> 'cd ~/jesty-public/jesty-server && sudo ./scripts/install.sh --music-from local-music'
```

The installer always deploys to `/opt/jesty`; the copied checkout is only the
source. It stops an older `jesty.service` before starting. If another process
still holds the port, it prints that process and exits, so stop it (or use
`--port`) and rerun.

`hostname -I` can start with `127.0.1.1` because Raspberry Pi OS maps the
hostname to that loopback alias in `/etc/hosts`. The real LAN addresses come
from `ip -4 -o addr show scope global`, `tailscale ip -4` for the tailnet, and
the installer prints them at the end.

Logs: `sudo journalctl -u jesty.service -f`. The API also has a `/admin/` panel
with a live console.

To update an existing install, run the update script:

```bash
cd jesty-public/jesty-server
./scripts/update.sh
```

It runs `git pull` and then the installer in update mode: no packages, Docker or
.NET are touched, only the new build is published and the service is
restarted. The installer publishes into a staging directory while the old
build keeps serving, swaps it in and keeps the previous build for an automatic
rollback if the new one fails its health check. The database, music, `.env`
and `setup.json` are not touched. Pass the same `--dir`/`--user` options again
if you used custom ones. `git pull` alone only updates the source; the running
server keeps the old build until the installer runs.

If the server cannot pull from Git, copy the new source first and then run
`sudo ./scripts/install.sh --update`. When `install.sh` runs without a checkout
(for example from a downloaded copy), it builds from a temporary clone and does
not wire up the admin update card, since there is nothing on the server to pull
later; run the installer again to update such an install.

For automatic server updates, re-run the installer once from the checkout with
`--auto-update`:

```bash
cd jesty-public/jesty-server
sudo ./scripts/install.sh --update --auto-update
```

This enables `jesty-update.timer`, which runs `jesty-update.service` once a day
(around 04:00 with up to an hour of jitter) and only restarts the server when the
checkout is a clean, fast-forwarded copy of the branch. Use `--no-auto-update` to
remove the timer again. If the admin **Server update** card says the server was
not installed from a git checkout, the running install predates the update
wiring or came from a downloaded copy: run `./scripts/update.sh` once from the
checkout (or the install command above) to refresh `/opt/jesty/.env`, the
root-owned helper and the systemd units.

The same update is available from the app: admins get a **Server update** card
on their profile page. The installer registers `jesty-update.service` (a
separate unit, so stopping `jesty.service` for the rebuild cannot kill it) and
records the checkout path in `.env` (`Update__SourceDir`). The service account
never gets sudo rights on `git` or on the installer: it can only call a
root-owned helper, `/usr/local/libexec/jesty-update`, which answers a fixed set
of read-only git queries and runs the installer only after proving the checkout
is a clean, fast-forwarded copy of `origin/<branch>`. The card stays disabled
while a listening party has listeners and only turns green when the checkout is
behind its upstream. Re-run `install.sh` once on an existing server to add these pieces;
the previous sudoers file is kept next to it as `jesty-update.bak` (sudo ignores
files whose names contain a dot).

Git refuses to read a checkout owned by another user (`fatal: detected dubious
ownership`). The installer records the checkout owner as the updater user and
adds the checkout to `safe.directory` for the service account, the owner and
root, so the admin card keeps working even when the repository lives in someone
else's home. Re-run `install.sh` after moving the checkout.

The installer no longer adds the service account to the `docker` group: the
API reaches PostgreSQL and MongoDB over loopback, and Docker's group is
equivalent to root. Installs that already had the membership have it removed
the next time `install.sh` runs.

### Backup and restore

`scripts/backup.sh` dumps PostgreSQL, MongoDB (the application logs), `.env`
and `setup.json` into a timestamped folder under `/var/backups/jesty` (mode 700,
root-only) and points `latest` at it. Add `--with-music` to include the audio
files; the library is often the largest part, so it is opt-in.

```bash
cd jesty-public/jesty-server
sudo ./scripts/backup.sh
sudo ./scripts/backup.sh --with-music --output /mnt/backup/jesty
```

Restore stops `jesty.service` for the duration, puts the configuration and both
databases back and starts the service again if it was running. `--restore-music`
also copies the music folder from the backup; `--skip-config` leaves `.env` and
`setup.json` untouched so a new server can import only the data from an existing
backup:

```bash
# Install the server first, then restore into it.
sudo ./scripts/restore.sh --from /var/backups/jesty/jesty-backup-20261216-013000
sudo ./scripts/restore.sh --from /var/backups/jesty/latest --restore-music
```

The scripts accept the same layout overrides as the installer (`--dir`, `--data`,
`--music`, `--user`). A simple nightly cron entry keeps the last few copies:

```cron
15 3 * * * cd /home/pi/jesty-public/jesty-server && ./scripts/backup.sh --output /mnt/backup/jesty
```

Only root can read the backup folder: it contains `.env` and full database dumps,
so copy it off the server encrypted or keep the destination private.

### Keep it running across reboots

The installer enables `jesty.service` and Docker, and the unit has
`Restart=always`, so the API comes back after a crash, a panel restart or a
reboot. PostgreSQL and MongoDB use `restart: unless-stopped`.

For Tailscale, do these once:

```bash
sudo systemctl enable --now tailscaled
sudo tailscale up            # or paste an auth key in the admin panel
```

Then open the Tailscale admin console → **Machines** → the Pi → **Disable key
expiry**, so an unattended server does not drop off the tailnet after the
node key expires.

Serve/Funnel must run in the background. The panel's **Start tunnel** button
already uses `--bg` and the API re-applies it at every boot from `setup.json`
(`mode: tunnel`, `tunnelProvider: tailscale`). The manual equivalent is:

```bash
tailscale serve  --bg --https=443 http://127.0.0.1:5080   # tailnet only
tailscale funnel --bg --https=443 http://127.0.0.1:5080   # public
```

Do not use `tailscale serve 5080` without `--bg`: it runs in the foreground and
dies when the terminal or SSH session closes.

After a reboot, check:

```bash
systemctl is-enabled jesty docker tailscaled
systemctl status jesty --no-pager
curl -s http://127.0.0.1:5080/health
tailscale serve status
```

### Accounts and roles

- The first account registered on a fresh server becomes the **admin**; later
  accounts are regular users. Existing databases promote their oldest account
  during migration.
- Only admins can scan, edit and delete songs and manage the server. Any
  signed-in listener can upload audio files.
- Set `Registration__Enabled=false` to close sign-ups once your accounts exist.
- Admins can require an invite code for every account after the first. Toggle it
  from the profile page (or `PUT /api/server/settings`); the first account on a
  fresh server never needs a code. Admins create codes from the profile page (or
  `POST /api/invites`), each with an optional note, expiry, and maximum number of
  uses (unlimited by default), so one code can invite several friends.
- Sign in with either your username or your email address.
- Five wrong passwords lock an account for five minutes (login also has an
  IP rate limit).

### Forgot the password

There is no email recovery because the server is self-hosted. There are two ways
to reset a password:

- **Another listener forgot theirs:** an admin opens **Profile → Server →
  Accounts** in the web/desktop app and presses **Reset password**. The server
  generates a one-time password, clears any login lockout and signs that
  account out everywhere; the admin copies the password and passes it on. The
  listener can change it from their own account settings afterwards.
- **The admin forgot theirs, or nobody can sign in:** reset any account
  (including the admin) from the server console, whether the service is running
  or not:

```bash
sudo /opt/jesty/reset-password.sh <username-or-email>
```

The script reads the same `.env` as the service, sets a new password, clears
the login lockout and signs every session of that account out. Without
`--password` it prints a freshly generated password once:

```bash
sudo /opt/jesty/reset-password.sh admin
# Password updated for 'admin'. Every session of that account was signed out.
# New password: XxXxXxXxXxXxXxXxXx
```

Or pick the password yourself (12–1024 characters):

```bash
sudo /opt/jesty/reset-password.sh admin --password 'a long new password'
```

`scripts/install.sh` (and `--update`) installs the wrapper at
`/opt/jesty/reset-password.sh`. From a checkout, run the same command with the
API's environment (`ConnectionStrings__Default`, `Jwt__SigningKey`):
`dotnet run --project jesty-server -- --reset-password admin`.

### Admin panel

The API serves a self-contained admin panel at `/admin/` (and at `/` when no
bundled Web UI is present). When `wwwroot/index.html` exists — as in the Docker
image and packaged deployments — the Web UI is served at `/` instead. The panel
has four tabs: **Overview** (live CPU, memory,
disk, library and request charts), **Setup** (network mode, tunnel, restart and
the music folder), **Sync** (sync key, peers, pairing code, QR and per-peer
disk-space estimate) and **Console** (live server logs plus a small command
line). It is plain HTML/CSS/JS in `wwwroot/admin/`, so it needs no Node build
step.

On a fresh install, create the first account (it becomes the admin) from the
server itself (or through an SSH tunnel, see above), then choose how the server
is exposed:

- **LAN** — listens on `0.0.0.0`; other devices on the same network can connect.
- **Public IPv4** — also listens on `0.0.0.0`; you must forward the port on your
  router. The panel warns when the machine has no public IPv4 address. Many
  ISPs use CGNAT, where this cannot work at all.
- **Tunnel** — listens on `127.0.0.1` and publishes the API through a tunnel,
  which works behind CGNAT. Pick a provider in the panel:
  - **Cloudflare** runs `cloudflared tunnel run` with a token from Zero Trust →
    Networks → Tunnels. On Linux the matching `cloudflared` binary is downloaded
    once into `<data>/bin`; on other platforms install it or set
    `Tunnel:Binary`.
  - **Tailscale** uses the installed `tailscale` daemon. **Funnel** exposes the
    server on the public internet, while **Serve** keeps it reachable only from
    your tailnet. Install Tailscale on the server
    (`curl -fsSL https://tailscale.com/install.sh | sh`), log in with
    `sudo tailscale up` or paste an auth key in the panel, and allow the API's
    service user to manage it (`sudo tailscale set --operator=<user>`). Funnel
    requires HTTPS certificates and Funnel enabled in the tailnet settings. The
    panel also detects a Funnel/Serve started from the CLI and shows it as
    running. The auth key is stored in the setup file and passed to the CLI
    through the environment, so it never appears in `ps`. Set `Tailscale:Binary`
    when the CLI is not on the PATH.

Saving a different mode or port requires a restart; the panel shows a "Restart
required" badge and a restart button, then waits for `/health` to come back.
The setup file lives at `Setup:FilePath` or `~/.local/share/jesty/setup.json`
(mode `0600` because it may hold the tunnel token). The tunnel token is never
returned by the API. `--urls` / `ASPNETCORE_URLS` always overrides the saved
setup, and `Setup:AllowRestart=false` disables restarting from the panel. With
`Authentication:Enabled=false` the panel opens without a login, so only do that
on a trusted network.

For a Pi, run the API under systemd with `Restart=always` so a panel-triggered
restart comes back automatically.

### Security and exposure

- **Create the admin before exposing the port.** Until the first account exists,
  remote first-run setup is disabled: create it from the server itself or over an
  SSH tunnel. Do not set `Setup__AllowRemoteFirstAdmin=true` on a network you do
  not control. Once the admin exists, sign-ups still require an invite by default
  (`Registration:RequireInvite=true`); disable registration entirely with
  `Registration__Enabled=false` if you do not expect more accounts.
- **LAN mode is plain HTTP.** Passwords, access tokens, invite codes and the sync
  key travel unencrypted. On an untrusted network use Tailscale Serve or Funnel
  (both HTTPS) or a TLS reverse proxy, list the proxy in
  `ForwardedHeaders:KnownProxies`, and stop exposing the raw port.
- **Secrets.** Keep `.env` at mode `0600` (the installer does), never commit it,
  and replace the `.env.example` placeholders before the first start. Losing
  `Jwt__SigningKey` signs everyone out; losing `POSTGRES_PASSWORD` locks the API
  out of its database.
- **Sync key.** `GET /api/sync/config` returns a key that grants read access to
  the whole library manifest and its audio files. Treat it like a password, share
  it only over HTTPS/Tailscale, and rotate it with `POST /api/sync/key/rotate` if
  it leaks (`GET /api/sync/pairing` embeds it in a one-line code).
- **Backups.** The state is PostgreSQL, the music folder, `.env` and
  `setup.json`:

  ```bash
  docker compose -f jesty-server/docker-compose.yml exec -T db \
    pg_dump -U jesty -d jesty > jesty-backup.sql
  sudo tar czf jesty-data.tgz \
    /var/lib/jesty/music /opt/jesty/.env /var/lib/jesty/.local/share/jesty/setup.json
  ```

  Restore the dump with `psql -U jesty -d jesty < jesty-backup.sql` inside the
  `db` container and unpack the archive back to the same paths. MongoDB only holds
  logs and does not need a backup unless you keep the request history.

### Using the UI against another server

The UI can point at any server from the profile page or the sign-in screen. Add
the UI's origin to `Cors:AllowedOrigins` on that server (for example
`Cors__AllowedOrigins__0=https://my-ui.example.com`). Behind a reverse proxy, list
its IP in `ForwardedHeaders:KnownProxies` so rate limiting sees real client IPs,
and terminate TLS there.

### Recommendations

`GET /api/home` returns "Recommended for you" songs and albums, recently played songs, and a
"Listeners like you" shelf. With no external catalogue, scores come from your likes,
playlists and play history (recent plays weigh more), shared-playlist co-occurrence,
other users with overlapping likes, and how much a track sounds like the music you
already play (content similarity over the analysed audio and genre); every item
carries a reason. Plays weigh by engagement: a full listen counts most, a partial
listen less, a quick skip counts against the track and its artist, and a play whose
result never reached the log stays a weak positive instead of a skip. Content is what
carries a sparse personal library, where collaborative signals are thin. A new
library with no history still opens on newly added music, but the picks are spread
across sound profiles instead of one album. Plays are recorded with
`POST /api/songs/{id}/played`.

The community shelf compares your play history with every other listener's (a
recency-decayed cosine over played songs) and offers what they play and you have
not heard yet, so similar taste counts more than raw popularity; with no history it
falls back to what the server plays most. The same content filters apply.

`GET /api/songs/{id}/similar` is a direct "more like this song" list. It ranks the
whole library by content similarity to that song alone, ignoring play history,
likes and the Home filters, so a familiar track and one you have never played
compete the same way.

`POST /api/recommendations` continues a queue. It accepts `seedSongId`, the track
the queue started from: its genre, sibling genres and sound lead the picks (content
similarity up to 2.5), and the tracks you play within three places of it in the same
listening session count for more (forward plays more than backward, aggregated per
artist, `6·log(1+weight)`, decayed with the 30-day half-life), so a pairing can cross
genres. The first picks stay in the seed's lane — its sound, sibling genres, session
neighbours — while the rest of the queue follows the model. Liked tracks are eligible
in radio (Home still hides them); recency weighting keeps a favourite you just played
from dominating, Discover (familiarity 0) excludes them, and Familiar (familiarity 1)
treats a like as a known track and softens the recent-play cooldown. The Home filters
are accepted too, so the radio keeps the chosen mix.

**The live window.** A seeded queue follows the current session, but the window has
to start at the right place or the vibe before the station would keep voting. The
client sends `stationStartedAt` with every request: the ISO time it started the
queue (a single-track start, or the track a playlist ran out on). The server uses
`max(now − 45 min, stationStartedAt)` as the cutoff, so plays from before the station
never enter the profile. This matters on the very first request: `POST
/api/recommendations` can beat `POST /api/songs/{id}/played` by a few milliseconds,
and without the client timestamp the seed's last play in the database could still be
the previous session's. Older clients that send no timestamp fall back to the seed's
latest play when it is inside the window. A client clock ahead of the server is
clamped to `now`, never hiding the whole window.

For a station younger than ten minutes whose seed play row has not landed yet, the
seed itself joins the live profile with a weight equal to everything heard since.
That keeps the first batch anchored to the clicked track instead of the previous
vibe; once the play row exists, its real engagement weight takes over. Tracks
skipped inside the window push their artist (×0.75) and genre (×0.8) away, while
the live fit is a bounded multiplier (0.7–1.5), so the session can move the order
without erasing a strong separate signal.

The same endpoint accepts `preset` (`for-you`, `right-now`, `rediscover`,
`deep-cuts`, `fresh`), `familiarity` (0–1), `hideRecent`, `likedArtistsOnly`,
`genre`, `yearFrom`, `yearTo`, `energy` and `valence`. Genre and year filter the
candidate pool using the tags stored on each song; the two mood values compare
against `song_features` and are ignored when a track has no features. The
response also carries the facets the UI needs: the genre list, the minimum and
maximum year, and how many songs have been analysed.

`GET /api/home` also accepts `refresh`, a client token used to bypass the cached
shelf. Artists can be permanently excluded from Home and radio with
`GET/POST /api/recommendations/blocked-artists` and
`DELETE /api/recommendations/blocked-artists?artist=...`; blocking removes every
track credited to that artist, including guest credits. `POST
/api/recommendations/feedback` stores `more` / `less` for a song.

### Server sync

One server can pull the library of another. Only songs are synced; the peer's
playlists are never copied. The admin
**Sync** tab owns the key, peers, pairing code, QR and the disk-space estimate.
The key is generated only when the panel is opened, compared in constant time,
and grants read access to the manifest and audio files only.

- `GET /api/sync/config` (admin) — sync key, peers and the current job.
- `POST /api/sync/key/rotate` (admin) — replace the key.
- `GET /api/sync/pairing` (admin) — one-line pairing code plus URL and key.
- `POST /api/sync/peers/pair` (admin) — add a peer from `{ "code", "name"? }`.
- `POST /api/sync/peers` (admin) — add a peer from `{ "name", "url", "key" }`.
- `DELETE /api/sync/peers/{id}` (admin) — remove a peer.
- `GET /api/sync/peers/{id}/plan` (admin) — read the peer's manifest and return
  `requiredBytes`, `requiredWithHeadroomBytes`, `availableBytes`, `canStart`,
  `missingSongs`, `skippedSongs` and a `reason` when the sync would not fit.
- `POST /api/sync/peers/{id}/run`, `GET /api/sync/status`, `POST /api/sync/cancel`
  (admin) — start, poll and cancel a sync.
- `GET /api/sync/manifest`, `GET /api/sync/songs/{id}/file` — peer-facing; require
  `X-Jesty-Sync-Key`, not a bearer token.
- `GET /api/sync/shared-playlists`, `GET /api/sync/shared-playlists/{id}`,
  `POST …/{id}/import`, `POST/DELETE …/{id}/dismiss` — a listener browses, copies
  or hides a playlist learned from an older sync; new syncs no longer share
  playlists.

Songs already in the local library are skipped by normalised title and artist
plus a duration within a few seconds. Playlists learned before this rule expire
after `Sync:SharedPlaylistRetentionDays` (default 7; `0` disables expiry). The peer's
manifest and each file are size-capped, so a misbehaving peer cannot fill the
disk or memory of the machine pulling from it.

**Disk space.** A sync writes on the server that pulls, so that is where the
space is needed; the server being pulled only reads its files. Before starting,
the panel asks for a plan: the server sums the sizes of the songs that would
actually be downloaded (after the duplicate matching), adds 512 MB of headroom,
and compares that with the free space on the local library volume. The peer row
shows both numbers, and **Sync now** is disabled when the sync does not fit. The
same check runs again before each file, so a disk that fills up stops the sync
with a readable message instead of failing halfway.

### Messaging

Listeners can send a text or a song/artist/album/playlist card. The sender and
recipient are the only accounts that can read a conversation, and a playlist
card can only reference a playlist its sender owns. Every message can carry a
short note. The multi-recipient share dialog sends the same card to several
friends, one request per recipient. Album card covers are restricted to the
Deezer CDN because the recipient's browser loads them automatically; the album
link stays a normal click-through.

- `GET /api/users/search?q=` — search accounts by username (2–64 characters).
- `GET /api/users/{userId}/profile` — another account's public profile.
- `GET /api/messages/threads` — conversations with unread counts.
- `GET /api/messages?withUserId=&before=&limit=` — one conversation, newest first.
- `POST /api/messages` — send a card or text.
- `POST /api/messages/read` — mark a conversation read from `{ "withUserId": "..." }`.
- `GET /api/messages/unread` — total unread count.
- `GET /api/messages/{id}/playlist` — open a private playlist shared in that
  conversation; `POST …/copy` copies it; `GET …/cover` serves its cover.

### New release notifications

`GET /api/notifications/releases` returns albums and EPs released in the last
`Releases:WindowDays` days by the artists on this listener's history (plays and
likes, not just the library). The check runs in the background once a day and the
endpoint only reads its cache, so a poll costs nothing and the Pi makes a handful
of Deezer calls per day; Deezer is already used for genre lookup and needs no API
key. Artists are matched by name, releases are cached per artist for
`Releases:CacheHours`, and `Releases:Enabled` turns the whole feature off.

Phones register their APNs token with `POST /api/notifications/devices`
(`{ "token": "…", "platform": "ios" }`) and remove it with `DELETE
/api/notifications/devices/{token}`. When the daily check finds a release a
listener has not been told about, it sends one alert listing up to three albums;
`release_notification_states` remembers the newest date already pushed so the
next check does not repeat it. Tokens Apple rejects are deleted.

Push needs an APNs key from an Apple Developer account. Create a Key with the
"Apple Push Notifications service (APNs)" capability, download the `.p8`, then set
`Push:Enabled` to `true`, `Push:KeyPath` to the file, `Push:KeyId` and
`Push:TeamId` from the portal, and `Push:BundleId` to `com.jesty.ios`. Development
installs use `Push:Environment` `sandbox` with the app's `aps-environment` set to
`development`; TestFlight/App Store builds use `production`. Without a key the
server simply does not push, and the bell in the app still works. For the Docker
compose setup set `PUSH_ENABLED=true`, `PUSH_KEY_PATH`, `PUSH_KEY_ID`,
`PUSH_TEAM_ID`, `PUSH_ENVIRONMENT` in `.env` and copy the `.p8` into the
`jesty-app-data` volume under `/data/keys/`. Only new-release and message pushes
are sent; syncing playlists from paired servers does not generate pushes.

Original audio files stay on the local filesystem and are never uploaded or
modified.

The database listens on `127.0.0.1:5432`; the API command above binds only to
localhost. The API applies its EF Core migrations at startup. Set `Music__Root`
to another local directory if needed. Audio reaches the library either through
the upload dialog, by copying files into `Music__Root` (a background watcher
indexes new or changed files every `Library:ScanIntervalSeconds`, 90 seconds by
default, and starts the audio analysis and metadata/popularity lookup
automatically), or by running a scan (`POST /api/songs/scan`). The scanner
indexes the files in place and files each track under its album folder from the
embedded metadata. Clients refresh themselves when `libraryVersion` from
`/api/library/meta` changes, so no admin client has to be open for the library
to stay current.

Mood analysis is optional and needs `ffmpeg` plus Python 3 with `numpy` (the
install script installs `python3-numpy` through apt, dnf or pacman). Configure it
under `Analysis` in `appsettings.json`:

| Key | Default | Meaning |
|---|---|---|
| `Analysis:Python` | `python3` | interpreter used to run the script |
| `Analysis:Script` | `analyze-audio.py` | resolved next to the executable, then next to the repository |
| `Analysis:MaxSeconds` | `120` | how many seconds per track to decode; enough for reliable energy/valence |

`GET /api/library/analysis` reports `running`, `processed`, `total`,
`analyzed`, `message` and the start/finish timestamps;
`POST /api/library/analysis` (admin) starts a job, and
`POST /api/library/analysis/cancel` stops the running one (it kills the python
process tree and marks the run as cancelled). The script checkpoints its JSON
atomically every 25 tracks or 30 seconds, so a cancel, timeout or crash keeps the
tracks it already finished: the server imports that partial file before marking
the run finished, and the next run skips those tracks through `--existing`.
Only the work since the last checkpoint (at most half a minute) is lost.
Starting, cancelling and finishing
all take the same in-process lock, and the process handle is registered under it,
so a cancel cannot miss a run that is just starting. Only one job runs at a time,
results are written to `song_features` and cached per file path, so a second run
only processes new or changed files; the server passes the still-valid paths to
the script as `--existing` and deletes the temporary JSON afterwards. Uploads
start the analysis automatically; a plain library scan does not, so after adding
songs another way, run the job again and it will only decode the new files. If an
upload arrives while the analyser is busy, one more run is queued. The script computes BPM, energy, valence,
danceability, brightness and acousticness from the decoded audio itself — no tags
required — plus 13 MFCC means and 13 deviations (content similarity skips c0 in both
blocks because it tracks loudness, and scores the timbre separately from the mood).
Features carry the analyser version, so after an upgrade the next run re-analyses the
whole library rather than trusting the old cache. The script prints
`[jesty] {"processed":N,"total":M}` lines so the server can show progress. 

Genre lookup is optional and needs no key or extra software: it queries Deezer's
public API (`api.deezer.com`) for tracks whose genre is missing, searching by
artist and title and reading the album's genre. Configure the politeness delay
under `Genres`:

| Key | Default | Meaning |
|---|---|---|
| `Genres:DelayMilliseconds` | `250` | wait between Deezer requests (each song costs up to three) |

`GET /api/library/genres` reports `running`, `processed`, `total`, `tagged`,
`message`, `matches` and the timestamps; `POST /api/library/genres` (admin)
starts a job. It looks at every song missing a genre **or** whose album is
missing/placeholder,
keeps a looked-up value across rescans (`genre_from_tags` / `album_from_tags`),
and queues one more run if an upload finishes while it is busy. The status also
carries the last `matches` (up to 40) so clients can show what was found, and
while a run is in progress `POST /api/songs/import` answers `409`, so an upload
never queues a second pass over the same songs. A playlist name is
never a valid album: when the stored album equals the name of a playlist that
contains the track (what older libraries produced), the job replaces it
with Deezer's album. A search happily returns the original track when asked
about a parody or a cover, so both the title and the artist have to match the
result before its album is used; otherwise the song keeps no album. Uploads that
put the real artist in the title ("Chief Keef - Love Sosa" from the channel
"DGainz") match through that prefix, and the row adopts Deezer's artist and title.
It also downloads the album cover into `song_covers`, which
the cover endpoint serves before the embedded picture, and moves a track out of a
playlist folder or `Unknown Album` into `<Music:Root>/<album>` so the disk matches
the library. Files whose album came from their own tags keep the folder you chose;
albums filled by an earlier run are moved on the next run too, and a playlist name
that never matched is cleared from the album column. Upload-packaged titles
are cleaned up at the same time and without a request: the artist prefix
(`Metro Boomin - "Song"`), the upload markers (`(Official Video)`, `[4K]`,
`(Prod. X)`) and channel suffixes in the artist (`Lil Baby Official`,
`NirvanaVEVO`, `Artist - Topic`) are stripped, so the row shows the song. Songs
edited by hand (`metadata_edited`) keep what the user typed. Deezer localises its
genre names to the server's country, so the job reads the genre *id* and stores
the canonical English name; it also translates names stored by older runs
("Dans" → "Dance") without touching genres that came from the files' own tags.
Imports start it automatically, like the audio analysis. A Raspberry Pi deployment can use the admin panel's LAN or
tunnel mode; no separate UI build is required.

## Project layout

- `Program.cs` — HTTP endpoints, middleware, and application startup.
- `Contracts/` — request and response types.
- `Domain/` — song, account, refresh-token, playlist, and liked-song entities.
- `Infrastructure/` — EF Core context and database migrations.
- `Services/` — scanning, imports, auth, recommendations, messaging, parties, sync and playback tickets.
- `tests/` — server tests including `MessagingServiceTests`, `PartyServiceTests`, `ServerSyncServiceTests`, `RecommendationServiceTests` and `ReleaseNotificationServiceTests`.
- `music/` — local library root (gitignored; create it and add audio files).

## Radio DJ add-on

The optional AI Radio DJ runs a local Chatterbox Turbo voice server and an
Ollama model next to the API and speaks short FM-style intros between queued
tracks on Web/Desktop. Start it with the preflight helper (checks RAM, disk,
GPU/VRAM and Docker's GPU runtime, then starts the overlay and pulls the Ollama
model when the machine can handle it):

```bash
sh scripts/radio-dj-setup.sh --check
sh scripts/radio-dj-setup.sh
```

For a fresh install, `scripts/docker-setup.sh --with-radio-dj` runs it
automatically. The manual equivalent is:

```bash
docker compose -f docker-compose.yml -f docker-compose.radio-dj.yml up -d
docker compose -f docker-compose.yml -f docker-compose.radio-dj.yml exec ollama ollama pull llama3.2:3b
```

Put the reference WAV in `radio-dj-voices/jesty-dj.wav` (see
`radio-dj-voices/README.md`), then configure the station name, voice(s), style
and pronunciation hints from Admin → Setup → Radio DJ. The admin card shows a
live **Not configured / Unreachable / Ready** status, a **Check again** button
and a copyable setup command. The full setup, GPU, voice-rotation and
audio-mastering notes live in [`../docs/RADIO_DJ.md`](../docs/RADIO_DJ.md).

## Database

PostgreSQL database: `jesty`. The application owns these tables:

| Table | Columns |
|---|---|
| `songs` | `id` UUID primary key, `title` varchar(300) not null, `artist` varchar(300) nullable, `album` varchar(300) nullable, `album_from_tags` boolean not null default true, `genre` varchar(100) nullable, `genre_from_tags` boolean not null default true, `year` integer nullable, `file_path` text not null unique, `format` varchar(20) not null, `duration_seconds` integer nullable, `size_bytes` bigint not null, `modified_at` timestamptz not null, `indexed_at` timestamptz not null, `metadata_lookup_at` timestamptz nullable |
| `song_covers` | `song_id` UUID primary key references `songs`, `content_type` varchar(32) not null, `data` bytea not null, `updated_at` timestamptz not null; album art filled in from Deezer, served before the embedded picture |
| `song_features` | `song_id` UUID primary key references `songs`, `bpm` double precision nullable, `energy`, `valence`, `danceability`, `brightness`, `acousticness` double precision not null, `analyzed_at` timestamptz not null, `analyzer_version` varchar(32) not null |
| `users` | `id` UUID primary key, `username` varchar(64) not null unique, `email` varchar(254) nullable and unique when present, `password_hash` text not null, `role` varchar(16) not null, `failed_login_count` integer not null, `lockout_end` timestamptz nullable, `avatar_content_type` varchar(32) nullable, `avatar_data` bytea nullable, `created_at` timestamptz not null, `last_seen_at` timestamptz nullable, `current_song_id` UUID nullable |
| `invite_codes` | `id` UUID primary key, `code` varchar(32) not null unique, `note` varchar(200) nullable, `created_by_user_id` UUID not null, `created_at` timestamptz not null, `expires_at` timestamptz nullable, `max_uses` integer nullable (null means unlimited), `use_count` integer not null default 0, `last_used_at` timestamptz nullable, `last_used_by_user_id` UUID nullable |
| `server_settings` | single row (`id` = 1): `require_invite` boolean not null default true, `sync_key` varchar(100) nullable |
| `refresh_tokens` | `id` UUID primary key, `user_id` UUID references `users`, `token_hash` char(64) not null unique, `created_at` timestamptz not null, `expires_at` timestamptz not null, `revoked_at` timestamptz nullable, `replaced_by_id` UUID nullable, `grace_used_at` timestamptz nullable |
| `playlists` | `id` UUID primary key, `user_id` UUID references `users` with cascade delete (the owner), `name` varchar(100) not null, `created_at` and `updated_at` timestamptz not null |
| `playlist_members` | `playlist_id` + `user_id` composite primary key, `added_at` timestamptz not null; users invited to add/remove songs on someone else's playlist |
| `playlist_songs` | `id` UUID primary key, `playlist_id` UUID references `playlists`, `song_id` UUID references `songs`, `position` integer not null, `added_at` timestamptz not null; repeated song IDs are allowed |
| `liked_songs` | `user_id` UUID references `users`, `song_id` UUID references `songs`, `liked_at` timestamptz not null; composite primary key `(user_id, song_id)` |
| `play_events` | `id` UUID PK, `user_id` → `users`, `song_id` → `songs`, `played_at` timestamptz, `session_id` UUID nullable, `source` varchar(32), `source_id` UUID, `recommendation_reason` varchar(300), `recommendation_rank` integer, `device` varchar(32), `ended_at` timestamptz, `listened_seconds` integer, `duration_seconds` integer, `completed` boolean nullable, `skipped` boolean nullable |
| `recommendation_feedback` | `id` UUID PK, `user_id` → `users`, `song_id` → `songs`, `kind` varchar(8) (`more`/`less`), `created_at`; unique `(user_id, song_id)` |
| `blocked_artists` | `id` UUID PK, `user_id` → `users`, `artist_name` varchar(200), `created_at`; indexes on `(user_id, artist_name)` and `(user_id, created_at)` |
| `direct_messages` | `id` UUID PK, `sender_id`/`recipient_id` → `users`, `kind` varchar(16), `song_id` → `songs` (set null), `artist_name`, `album_name`, `album_artist`, `album_cover_url`, `album_url`, `playlist_id` → `playlists` (set null), `playlist_name`, `playlist_song_count`, `text` varchar(1000), `created_at`, `read_at` |
| `collection_covers` | `id` UUID PK, `scope` varchar(16), `user_id` → `users` nullable (null = shared library cover), `content_type` varchar(32), `data` bytea, `updated_at` |
| `push_devices` | `id` UUID PK, `user_id` → `users`, `token` varchar(200) unique, `platform` varchar(16), `created_at`, `updated_at` |
| `release_notification_states` | `user_id` PK → `users`, `last_notified_release_date` date, `last_seen_release_date` date, `updated_at` |
| `server_peers` | `id` UUID PK, `name` varchar(100), `base_url` varchar(500) unique, `sync_key` varchar(100), `created_at`, `last_sync_at`, `last_sync_error` varchar(1000) |
| `peer_songs` | `id` UUID PK, `peer_id` → `server_peers`, `remote_song_id` UUID, `local_song_id` UUID nullable → `songs`, `title` varchar(300), `artist`, `album`; unique `(peer_id, remote_song_id)` |
| `shared_playlists` | `id` UUID PK, `peer_id` → `server_peers`, `remote_playlist_id` UUID, `name` varchar(100), `remote_updated_at`, `synced_at`; unique `(peer_id, remote_playlist_id)` |
| `shared_playlist_songs` | `id` UUID PK, `shared_playlist_id` → `shared_playlists`, `position` integer, `peer_song_id` → `peer_songs` |
| `shared_playlist_imports` | `id` UUID PK, `shared_playlist_id` → `shared_playlists`, `user_id` → `users`, `local_playlist_id` UUID, `imported_at`; unique `(shared_playlist_id, user_id)` |
| `shared_playlist_dismissals` | `id` UUID PK, `shared_playlist_id` → `shared_playlists`, `user_id` → `users`, `dismissed_at`; unique `(shared_playlist_id, user_id)` |

EF Core migrations run at startup (`Database.MigrateAsync()`), so the recent
migrations (`AddDirectMessages`, `AddServerSync`, `AddBlockedArtists`,
`AddCollectionCovers`, `AddPushNotifications`, `AddReleaseSeenDate`,
`AddSharedPlaylistDismissals`, `AddRefreshGraceUsedAt`,
`AddSmartPlaylistsAndTasteProfile`, `EnableServerSearchUnaccent`) need no manual
SQL. `EnableServerSearchUnaccent` installs PostgreSQL's `unaccent` extension,
which server-side library search uses to match text without diacritics. Back up
first if you might roll back to an older build.

`file_path` is the absolute local filesystem path. The scanner updates the
existing row for a path rather than inserting duplicates. Original audio stays
on the local filesystem. User passwords are stored as ASP.NET Identity
PBKDF2 hashes; refresh tokens are stored as SHA-256 hashes. Playlist and like
rows are scoped to their owning user and cascade when a user or song is deleted.
New registrations require a unique email address. Email addresses are stored
locally and are not verified by sending email; the nullable column preserves
existing accounts until their owners add an address.

### Logs (MongoDB)

`docker compose up -d mongo` starts a MongoDB 7 instance bound to
`127.0.0.1:27018` (27018 so it never fights a MongoDB already installed on the
default port). The API writes two collections in the `jesty` database:

| Collection | Contents |
|---|---|
| `logs` | every application log line: level, category, message, exception and trace id |
| `requests` | one document per API call: method, path, status, duration, user, remote address and the error text the client received |

Both collections get a TTL index (`Mongo:RetentionDays`, 30 days by default), so
old documents are removed by MongoDB itself. Configure the connection with
`Mongo__ConnectionString` and `Mongo__Database`, or set `Mongo__Enabled=false` to
keep logs on the console only. If MongoDB is down the API keeps serving
requests, logs to the console and retries the connection every 30 seconds.

Admins can read the newest entries with `GET /api/server/logs?limit=200`, or
query MongoDB directly:

```bash
docker compose exec mongo mongosh jesty --eval 'db.logs.find().sort({timestamp:-1}).limit(5)'
docker compose exec mongo mongosh jesty --eval 'db.requests.find({statusCode:{$gte:400}}).sort({timestamp:-1}).limit(5)'
```

Every API failure answers with a JSON body such as
`{"error":"Your session expired...","traceId":"..."}`. Unhandled exceptions,
model-binding failures, 401/403/404/429 responses and rate-limit rejections all
carry a readable reason instead of a bare status code, and those reasons are
also stored in the `requests` collection.

### Listening status

Presence is tracked per client (the UI sends a stable `clientId`), so a tab or a
second device that is not playing no longer overwrites the song reported by the
device that is. Other users see the aggregated status in 30 second windows,
which keeps the list from flickering between a track and "Idle".

Each client also sends a readable device name and whether it can receive
playback. The server remembers which client *started* playing last, so the other
clients of the same account can pause: every presence answer carries
`shouldPause`, and `GET /api/devices?clientId=` returns the account's online
devices, the active one and any pending command. Selecting a device posts
`POST /api/devices/transfer` with the song and position; that device picks the
command up on its next poll, starts the track there, and the server makes it the
active device, which pauses the others. Devices that predate this feature keep
reporting presence but are marked `canTransfer: false` and cannot receive a
transfer yet.

## API

All endpoints are local-development endpoints and return JSON except where
noted. Song objects have `id`, `title`, nullable `artist`, `album`, `genre` and
`year`, `filePath`, `format`, `durationSeconds`, `sizeBytes`, `modifiedAt`, and
`indexedAt`. The scanner reads duration from local audio metadata. The UI shows
each song's duration and file size, and the summed duration for playlists.

| Method and path | Behavior |
|---|---|
| `GET /health` | Check API and PostgreSQL availability; returns `503` if the database is unreachable |
| `POST /api/auth/register` | Create an account from `{ "username": "...", "email": "...", "password": "...", "inviteCode": "..." }`; email is required and unique; `inviteCode` is required when the server requires invites and an account already exists; issue access/refresh tokens |
| `GET /api/auth/registration` | Public: report whether registration is open and whether an invite code is required |
| `POST /api/invites` | Admin: create an invite code from `{ "note": "...", "expiresInDays": 7, "maxUses": 5 }` (all optional; `maxUses` null means unlimited) |
| `GET /api/invites` | Admin: list invite codes with their status and use counts |
| `DELETE /api/invites/{id}` | Admin: revoke an invite code |
| `GET /api/server/settings` | Admin: read server options (`{ "requireInvite": true }` by default) |
| `PUT /api/server/settings` | Admin: update server options from `{ "requireInvite": true }` |
| `POST /api/presence` | Authenticated: heartbeat from `{ "songId": "...", "isPlaying": true, "clientId": "...", "deviceName": "..." }`; each client is tracked separately, and the answer is `{ "shouldPause": false }` (true when another device of the account took playback over) |
| `GET /api/devices` | Authenticated: the account's online clients (name, song, playing state, `canTransfer`), the active client id, `shouldPause` for the calling `clientId`, and any pending transfer command (delivered once) |
| `POST /api/devices/transfer` | Authenticated: move playback to another client of the same account from `{ "targetClientId": "...", "songId": "...", "positionSeconds": 12.5, "isPlaying": true }`; `404` when the device is offline |
| `GET /api/server/activity` | Authenticated: list users seen in the last three minutes with the song each is playing; results are published in 30 second windows |
| `GET /api/radio/search` | Authenticated: search the public Radio Browser directory (`?q=`, `?country=`, `?tag=`, `?limit=`); returns station stream URLs and stores nothing |
| `GET /api/radio/countries` | Authenticated: country list for the radio filters, cached for 12 hours |
| `GET /api/server/logs` | Admin: newest application and request logs from MongoDB, `?limit=` up to 1000 |
| `GET /api/setup/state` | Anonymous: first-run flag and, for admins, network addresses, saved setup, restart flag, tunnel state and Tailscale login status |
| `GET /api/setup/library` | Anonymous before the first account, admin afterwards: current library folder and the built-in fallback |
| `PUT /api/setup/library` | Admin, or loopback before the first account: save `{ "path": "/mnt/ssd/music" }`; the folder is created if missing and must be absolute, writable and outside `wwwroot` |
| `PUT /api/setup/network` | Admin, or loopback before the first account: save `{ "mode": "lan\|public\|tunnel", "port": 5080, "publicHostname": "...", "tunnelProvider": "cloudflare\|tailscale", "tunnelToken": "...", "tailscaleMode": "funnel\|serve", "tailscaleHostname": "...", "tailscaleAuthKey": "..." }`; an empty token or auth key clears it |
| `POST /api/setup/tunnel/start` | Admin: start `cloudflared` with the saved token; `400` when no token is configured |
| `POST /api/setup/tunnel/stop` | Admin: stop the tunnel process |
| `POST /api/setup/restart` | Admin: stop the server so the supervisor (systemd) restarts it; `Setup:AllowRestart=false` disables it |
| `GET /api/server/stats` | Admin: process and system metrics, disks, library counts, request totals/series and tunnel state |
| `GET /api/server/logs/live` | Admin: in-memory log ring buffer, works even when MongoDB is down |
| `POST /api/server/console` | Admin: run `help`, `status`, `scan`, `tunnel status\|start\|stop`, `logs [n]` or `setup` |
| `GET /api/server/update` | Admin: compare the installer's git checkout with its upstream and report `supported`, `available`, both revisions and the branch |
| `GET /api/server/update/state` | Admin: local-only update state (`available`, both revisions, `updateRunning`) without a git fetch; polled while an update runs |
| `POST /api/server/update` | Admin: start the update through the `jesty-update.service` systemd unit; `409` while a listening party has listeners, when nothing new is available or when the server was not installed from a checkout |
| `POST /api/auth/login` | Verify credentials (username or email) and issue access/refresh tokens |
| `POST /api/auth/refresh` | Rotate a refresh token and issue a new token pair |
| `POST /api/auth/logout` | Revoke the supplied refresh token |
| `GET /api/account/profile` | Authenticated: return the current user's id, username, and email |
| `PUT /api/account/profile/email` | Authenticated: update email from `{ "email": "..." }`; returns `409` if already used |
| `PUT /api/account/profile/password` | Authenticated: verify `currentPassword`, update to `newPassword`, revoke old refresh tokens, and return a replacement token pair |
| `GET /api/songs` | List indexed songs |
| `GET /api/songs/{id}` | Return one indexed song, or `404` |
| `GET /api/songs/{id}/cover` | Authenticated: return the cached Deezer cover when present, otherwise the embedded picture; `404` when neither exists |
| `DELETE /api/songs/{id}` | Admin: permanently delete the audio file under `Music__Root`, remove it from playlists and likes, and remove empty parent folders without deleting the music root |
| `POST /api/songs/scan` | Admin: index/update supported audio files under `Music__Root`; return discovered, added, updated, and removed counts. With `?ifCountChanged=true`, only perform the full scan when a supported file path is not yet indexed; also remove missing entries and their playlist/like references |
| `POST /api/songs/import` | Authenticated: copy supported audio files from multipart `files` fields (one per song, 250 MB per request) into the local `Music__Root` without overwriting existing files, then index them; analysis starts automatically when the import finishes |
| `POST /api/songs/{id}/playback` | Authenticated: issue a short-lived, song-scoped HttpOnly playback cookie and return a stream URL plus the ReplayGain-style `gainDb` from analysed loudness |
| `GET /api/songs/{id}/stream` | Authenticated with the playback cookie: stream the local audio file and support HTTP byte ranges/seeking |
| `PUT /api/songs/{id}` | Admin: edit `{ title, artist, album, genre, year }`; edited songs are not overwritten by rescans |
| `POST /api/songs/{id}/played` | Authenticated: record a play for recommendations |
| `GET /api/songs/{id}/similar?count=20` | Authenticated: songs ranked by content similarity to the given song, ignoring play history and Home filters; each result carries a reason |
| `GET /api/home` | Authenticated: song and album recommendations with reasons, recently played songs and filter facets; accepts `preset`, `familiarity`, `hideRecent`, `likedArtistsOnly`, `genre`, `yearFrom`, `yearTo`, `energy`, `valence` and `refresh` |
| `GET /api/recommendations/blocked-artists` | Authenticated: artists this listener excluded from Home and radio |
| `POST /api/recommendations/blocked-artists` | Authenticated: block `{ "artist": "..." }` |
| `DELETE /api/recommendations/blocked-artists?artist=...` | Authenticated: unblock one artist |
| `POST /api/recommendations/feedback` | Authenticated: store `more` / `less` for a song from `{ "songId": "...", "kind": "more\|less" }` |
| `GET /api/library/analysis` | Admin: status of the audio-analysis job (`running`, `processed`, `total`, `analyzed`, `message`) |
| `POST /api/library/analysis` | Admin: start analysis of the library; `409` while another job runs |
| `GET /api/library/genres` | Admin: status of the genre lookup (`running`, `processed`, `total`, `tagged`, `message`) |
| `POST /api/library/genres` | Admin: fill in missing genres from Deezer; `409` while another lookup runs |
| `GET /api/songs/liked` | Authenticated: list the current user's liked songs |
| `PUT /api/songs/{id}/like` | Authenticated: like a song; repeated requests are safe |
| `DELETE /api/songs/{id}/like` | Authenticated: remove a like; repeated requests are safe |
| `GET /api/ratings` | Authenticated: list this user's 1–5 star song ratings |
| `PUT /api/songs/{id}/rating` | Authenticated: set a rating from `{ "rating": 1..5 }` |
| `DELETE /api/songs/{id}/rating` | Authenticated: clear a rating |
| `GET /api/smart-playlists` | Authenticated: computed collections with descriptions and song counts |
| `GET /api/smart-playlists/{id}` | Authenticated: one computed collection (`recently-added`, `recently-played`, `on-repeat`, `forgotten-favourites`, `top-rated`, `never-played`) |
| `GET /api/recap?year=` | Authenticated: year-in-review totals, monthly plays and top songs, artists and genres from the listening log |
| `GET /api/playlists` | Authenticated: list the current user's playlists and track counts, including playlists shared with this user (`isShared`, `ownerUsername`) |
| `POST /api/playlists` | Authenticated: create a playlist from `{ "name": "...", "isPublic": true }` (public by default) |
| `GET /api/playlists/{id}` | Authenticated: return a playlist the user owns or can edit, including songs, members, `canEdit` and `isPublic` |
| `DELETE /api/playlists/{id}` | Authenticated: delete one of the current user's own playlists |
| `PUT /api/playlists/{id}/visibility` | Owner: show or hide the playlist on the public profile with `{ "isPublic": false }` |
| `DELETE /api/playlists/{id}/membership` | Member: leave a playlist someone invited you to (the owner deletes it instead) |
| `PUT /api/playlists/{id}/songs/{songId}` | Authenticated: add a song (owner or invited member); returns `409` if already present, or append another copy with `?allowDuplicate=true` |
| `DELETE /api/playlists/{id}/songs/{songId}` | Authenticated: remove one occurrence of the song from the playlist (owner or invited member) |
| `POST /api/users/{userId}/playlists/{playlistId}/copy` | Authenticated: copy someone else's playlist, songs, order and cover into the current user's library |
| `GET /api/playlists/{id}/members` | Authenticated: list the owner and the people the playlist is shared with |
| `POST /api/playlists/{id}/members` | Owner: invite a user by username (`{ "username": "..." }`) |
| `DELETE /api/playlists/{id}/members/{memberId}` | Owner: remove someone from a shared playlist |
| `GET /api/users/search?q=` | Authenticated: search accounts by username (2–64 characters) |
| `GET /api/users/{userId}/profile` | Authenticated: another account's public profile |
| `GET /api/messages/threads` | Authenticated: conversations with unread counts |
| `GET /api/messages?withUserId=&before=&limit=` | Authenticated: one conversation, newest first |
| `POST /api/messages` | Authenticated: send `{ "recipientUserId": "...", "kind": "text\|song\|artist\|album\|playlist", "songId"?, "artist"?, "album"?, "albumArtist"?, "albumCoverUrl"?, "albumUrl"?, "playlistId"?, "text"? }`; the multi-recipient share dialog sends one request per selected friend |
| `POST /api/messages/read` | Authenticated: mark a conversation read from `{ "withUserId": "..." }` |
| `GET /api/messages/unread` | Authenticated: total unread count |
| `GET /api/messages/{id}/playlist` | Authenticated: open a private playlist shared in that conversation |
| `POST /api/messages/{id}/playlist/copy` | Authenticated: copy that playlist into the listener's library |
| `GET /api/messages/{id}/playlist/cover` | Authenticated: cover for a shared playlist |
| `GET /api/artists?name=` | Authenticated: the artist's Deezer photo and discography merged with the library |
| `GET /api/library/root` | Authenticated: the current library folder |
| `GET /api/songs/{id}/lyrics` | Authenticated: synced lyrics, when available |
| `GET /api/songs/{id}/artwork` | Authenticated with a playback ticket: Media Session artwork |
| `POST /api/songs/{id}/listened` | Authenticated: record the outcome of a play |
| `GET /api/sync/config` | Admin: sync key, peers and current job |
| `POST /api/sync/key/rotate` | Admin: replace the sync key |
| `GET /api/sync/pairing` | Admin: one-line pairing code plus URL and key |
| `POST /api/sync/peers/pair` | Admin: add a peer from `{ "code", "name"? }` |
| `POST /api/sync/peers` | Admin: add a peer from `{ "name", "url", "key" }` |
| `DELETE /api/sync/peers/{id}` | Admin: remove a peer |
| `GET /api/sync/peers/{id}/plan` | Admin: estimate the missing songs, required free space and `canStart` for one peer |
| `POST /api/sync/peers/{id}/run` | Admin: start a sync |
| `GET /api/sync/status` | Admin: current sync job |
| `POST /api/sync/cancel` | Admin: cancel the running sync |
| `GET /api/sync/manifest` | Peer-facing (`X-Jesty-Sync-Key`): the library manifest |
| `GET /api/sync/songs/{id}/file` | Peer-facing (`X-Jesty-Sync-Key`): one audio file |
| `GET /api/sync/shared-playlists` | Authenticated: playlists offered by a synced peer |
| `GET /api/sync/shared-playlists/{id}` | Authenticated: one offered playlist with its tracks |
| `POST /api/sync/shared-playlists/{id}/import` | Authenticated: copy an offered playlist into the listener's library |
| `POST /api/sync/shared-playlists/{id}/dismiss` | Authenticated: hide an offered playlist |
| `DELETE /api/sync/shared-playlists/{id}/dismiss` | Authenticated: restore a dismissed playlist |

Example requests:

```bash
curl -X POST http://127.0.0.1:5080/api/songs/scan \
  -H 'Authorization: Bearer <admin-access-token>'
curl -X POST 'http://127.0.0.1:5080/api/songs/scan?ifCountChanged=true' \
  -H 'Authorization: Bearer <admin-access-token>'
curl -X POST http://127.0.0.1:5080/api/songs/import \
  -H 'Authorization: Bearer <access-token>' \
  -F 'files=@./Artist - Title.wav'
curl http://127.0.0.1:5080/api/songs \
  -H 'Authorization: Bearer <access-token>'
curl http://127.0.0.1:5080/api/songs/<song-id> \
  -H 'Authorization: Bearer <access-token>'
```

The scanner recognizes WAV, MP3, FLAC, M4A, AAC, OGG, and OPUS files, and reads
their duration, artist, album, genre and year without changing the original files.
The background watcher and the automatic scan at startup only run when the file
count changed, so **Rescan library** in the UI (`POST /api/songs/scan`)
is what re-reads the tags of every file, including tracks that were indexed
before you edited their metadata. Songs whose tags were edited in the UI are
never overwritten by a scan. If a file carries no genre or year tag, nothing is
invented — set it in the edit dialog. Placeholder values such as "Music",
"Unknown" or "Other" are treated as no genre: the scanner skips them when a file
lists several genres, and the Home facet never offers them. Uploads are copied
into the local music folder; source files are left untouched. Every track is
filed under its album folder from its metadata, using the same rule for uploads
and files placed on disk; a missing album falls back to `Unknown Album`. When a
filename is `Artist - Title.ext`, it uses those artist/title values; the
containing directory supplies the album name.

Registration accepts `{ "username": "...", "email": "...", "password": "...", "inviteCode": "..." }`;
login accepts `{ "username": "...", "password": "..." }` where the username may be
either a username or an email address. Refresh and logout
accept `{ "refreshToken": "..." }`. Registration requires a 3-64 character
username, valid unique email, and a password of at least 12 characters. Email
updates require a valid address and return `409` if the address is already in
use. Password changes require the current password and return a replacement
token pair after revoking existing refresh tokens. Access tokens last 15
minutes; refresh tokens last 90 days and rotate on use. Replaying a refresh
token that was rotated more than a minute ago rejects only that request without
touching the account's other sessions; a single replay inside that minute is the
race between two clients and returns a fresh pair, while a second replay of the
same token is rejected as well.
Logout revokes the refresh access; an already-issued access token remains valid
until it expires.

Authentication is on by default (`Authentication:Enabled=true` in
`appsettings.json`). With it on, every endpoint requires
`Authorization: Bearer <access-token>` except `/health`,
`POST /api/auth/register`, `POST /api/auth/login`, `POST /api/auth/refresh`,
`POST /api/auth/logout`, `GET /api/auth/registration` and `GET /api/setup/state`.
Before the first account exists, `POST /api/auth/register` and mutating
`/api/setup/*` requests are limited to loopback (or an operator who sets
`Setup:AllowRemoteFirstAdmin=true`). Admin routes require the `admin` role, and
the peer-facing `/api/sync/manifest` and `/api/sync/songs/{id}/file` authenticate
with `X-Jesty-Sync-Key` instead of a bearer token. Set
`Authentication__Enabled=false` only on a trusted local machine: every request
then acts as one local admin (there is no per-user isolation), and a missing
`Jwt__SigningKey` is generated ephemerally, so tokens do not survive a restart.
The playback ticket is limited to one song, stored in a song-scoped HttpOnly
cookie, and expires after 30 minutes. The stream endpoint honors HTTP range
requests so browsers can seek without downloading the whole file first.

## Tests

Run `dotnet test tests/Jesty.Local.Tests/Jesty.Local.Tests.csproj`.
Run `python3 -m unittest discover -s tests -p 'test_*.py'` for the Python
helpers; the audio analyser test needs `numpy`.
