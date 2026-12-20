#!/usr/bin/env bash
# One-shot installer for a Linux server (Debian/Ubuntu, Fedora, Arch).
#
#   sudo ./scripts/install.sh [options]
#
# It installs Docker, the .NET 10 SDK, ffmpeg, Python and (optionally)
# Tailscale, publishes the API, starts PostgreSQL/MongoDB and registers a
# systemd service called "jesty".
#
# Options:
#   --dir PATH         Application directory       (default /opt/jesty)
#   --data PATH        Data directory              (default /var/lib/jesty)
#   --music PATH       Audio directory             (default <data>/music)
#   --user NAME        Service user                (default jesty)
#   --port N           HTTP port                   (default 5080)
#   --music-from PATH  Copy existing music from here
#   --env-file PATH    Use this .env instead of generating one
#   --tailscale        Also install Tailscale
#   --repo URL         Git repository used when the script is not in a checkout
#   --branch NAME      Branch to clone             (default main)
#   --no-packages      Skip OS package installation
#   -h, --help         Show this help
set -euo pipefail

APP_DIR=/opt/jesty
DATA_DIR=/var/lib/jesty
MUSIC_DIR=""
SERVICE_USER=jesty
SERVICE_USER_SET=0
PORT=5080
UPDATE_WRAPPER=/usr/local/libexec/jesty-update
MUSIC_FROM=""
ENV_SOURCE=""
WITH_TAILSCALE=0
REPO="https://github.com/davidfilimon/jesty-public.git"
BRANCH=main
INSTALL_PACKAGES=1
UPDATE=0
PORT_SET=0
AUTO_UPDATE=0
AUTO_UPDATE_SET=0

usage() {
  cat <<'EOF'
Usage: sudo ./scripts/install.sh [options]

  --dir PATH         Application directory       (default /opt/jesty)
  --data PATH        Data directory              (default /var/lib/jesty)
  --music PATH       Audio directory             (default <data>/music)
  --user NAME        Service user                (default jesty)
  --port N           HTTP port                   (default 5080)
  --music-from PATH  Copy existing music from here
  --env-file PATH    Use this .env instead of generating one
  --tailscale        Also install Tailscale
  --repo URL         Git repository used when the script is not in a checkout
  --branch NAME      Branch to clone             (default main)
  --no-packages      Skip OS package installation
  update, --update   Rebuild and restart only; install nothing
  --auto-update      Install a daily timer that pulls and updates the server
  --no-auto-update   Remove the daily auto-update timer
  -h, --help         Show this help
EOF
}

while [[ $# -gt 0 ]]; do
  case "$1" in
    --dir) APP_DIR="${2:?}"; shift 2 ;;
    --data) DATA_DIR="${2:?}"; shift 2 ;;
    --music) MUSIC_DIR="${2:?}"; shift 2 ;;
    --user) SERVICE_USER="${2:?}"; SERVICE_USER_SET=1; shift 2 ;;
    --port) PORT="${2:?}"; PORT_SET=1; shift 2 ;;
    --music-from) MUSIC_FROM="${2:?}"; shift 2 ;;
    --env-file) ENV_SOURCE="${2:?}"; shift 2 ;;
    --tailscale) WITH_TAILSCALE=1; shift ;;
    --repo) REPO="${2:?}"; shift 2 ;;
    --branch) BRANCH="${2:?}"; shift 2 ;;
    --no-packages) INSTALL_PACKAGES=0; shift ;;
    update | --update) UPDATE=1; shift ;;
    --auto-update) AUTO_UPDATE=1; AUTO_UPDATE_SET=1; shift ;;
    --no-auto-update) AUTO_UPDATE=0; AUTO_UPDATE_SET=1; shift ;;
    -h | --help) usage; exit 0 ;;
    *) echo "Unknown option: $1" >&2; usage >&2; exit 1 ;;
  esac
done

if ! [[ "$PORT" =~ ^[0-9]+$ ]] || (( 10#$PORT < 1 || 10#$PORT > 65535 )); then
  echo "--port must be a number between 1 and 65535." >&2
  exit 1
fi

if [[ "$(id -u)" -ne 0 ]]; then
  echo "Run with sudo, for example: sudo $0" >&2
  exit 1
fi

if [[ "$UPDATE" -eq 1 ]]; then
  INSTALL_PACKAGES=0
fi

# An existing timer keeps auto-updating across later --update runs unless the
# caller explicitly turns it off (or --no-auto-update is passed).
if [[ "$AUTO_UPDATE_SET" -eq 0 && -f /etc/systemd/system/jesty-update.timer ]]; then
  AUTO_UPDATE=1
fi

# An existing setup file owns the port unless the caller named one. Read it
# before the port-conflict check, otherwise an update with a custom port checked
# 5080 and then started the app on a port nobody verified.
SETUP_FILE="$DATA_DIR/.local/share/jesty/setup.json"
if [[ "$PORT_SET" -eq 0 && -f "$SETUP_FILE" ]]; then
  SAVED_PORT="$(sed -n 's/.*"port": *\([0-9][0-9]*\).*/\1/p' "$SETUP_FILE" | head -n1 || true)"
  if [[ "$SAVED_PORT" =~ ^[0-9]+$ ]] && (( 10#$SAVED_PORT >= 1 && 10#$SAVED_PORT <= 65535 )); then
    PORT="$SAVED_PORT"
  fi
fi

# Keep the account an existing install already uses when --user was not given.
# Without this, re-running the installer (or the admin update, which runs this
# script with --update) on a server installed with a custom user silently moved
# the unit back to the default and left the sudo rules pointing at the old user.
if [[ "$SERVICE_USER_SET" -eq 0 && -f /etc/systemd/system/jesty.service ]]; then
  EXISTING_USER="$(sed -n 's/^User=//p' /etc/systemd/system/jesty.service | head -n1 | tr -d '[:space:]')"
  if [[ -n "$EXISTING_USER" ]]; then
    SERVICE_USER="$EXISTING_USER"
  fi
fi

if [[ -z "$MUSIC_DIR" ]]; then
  MUSIC_DIR="$DATA_DIR/music"
fi

# Temporary clone and build directories are removed on exit, however the run
# ends. They are created with mktemp so a local user cannot pre-plant a path
# that this script would later execute as root.
CLONE_DIR=""
BUILD_DIR=""
cleanup() {
  if [[ -n "$BUILD_DIR" ]]; then rm -rf "$BUILD_DIR"; fi
  if [[ -n "$CLONE_DIR" ]]; then rm -rf "$CLONE_DIR"; fi
  return 0
}
trap cleanup EXIT

# ---------------------------------------------------------------- packages --

PM=""
if command -v apt-get >/dev/null 2>&1; then
  PM=apt
elif command -v dnf >/dev/null 2>&1; then
  PM=dnf
elif command -v pacman >/dev/null 2>&1; then
  PM=pacman
fi

if [[ "$INSTALL_PACKAGES" -eq 1 ]]; then
  if [[ -z "$PM" ]]; then
    echo "Unsupported distribution: install git, curl, rsync, unzip, python3," >&2
    echo "ffmpeg and libicu manually, then rerun with --no-packages." >&2
    exit 1
  fi

  echo "==> Installing OS packages ($PM)"
  case "$PM" in
    apt)
      export DEBIAN_FRONTEND=noninteractive
      apt-get update -y
      apt-get install -y --no-install-recommends \
        ca-certificates curl git rsync unzip tar gzip xz-utils openssl \
        python3 python3-pip python3-venv python3-numpy libicu-dev iproute2
      apt-get install -y ffmpeg \
        || echo "warning: ffmpeg package unavailable; audio analysis will be unavailable."
      ;;
    dnf)
      dnf install -y ca-certificates curl git rsync unzip tar gzip xz openssl \
        python3 python3-pip python3-numpy libicu iproute
      dnf install -y ffmpeg \
        || echo "warning: ffmpeg package unavailable; audio analysis will be unavailable."
      ;;
    pacman)
      pacman -Sy --noconfirm --needed ca-certificates curl git rsync unzip tar gzip \
        xz openssl python python-pip python-numpy icu iproute2
      pacman -S --noconfirm --needed ffmpeg \
        || echo "warning: ffmpeg package unavailable; audio analysis will be unavailable."
      ;;
  esac
fi

# ------------------------------------------------------------------ docker --

if ! command -v docker >/dev/null 2>&1; then
  if [[ "$UPDATE" -eq 1 ]]; then
    echo "Docker is not installed. Run the full installer once first." >&2
    exit 1
  fi
  echo "==> Installing Docker"
  docker_script="$(mktemp)"
  curl -fsSL https://get.docker.com -o "$docker_script"
  sh "$docker_script"
  rm -f "$docker_script"
fi
if command -v systemctl >/dev/null 2>&1; then
  systemctl enable --now docker >/dev/null 2>&1 || true
fi
docker compose version >/dev/null 2>&1 \
  || { echo "The Docker Compose plugin is required." >&2; exit 1; }

# ------------------------------------------------------------------ dotnet --

install_dotnet() {
  if command -v dotnet >/dev/null 2>&1 \
    && dotnet --list-sdks 2>/dev/null | grep -q '^10\.'; then
    return
  fi

  if [[ "$UPDATE" -eq 1 ]]; then
    echo "The .NET 10 SDK is missing. Run the full installer once first." >&2
    exit 1
  fi

  echo "==> Installing the .NET 10 SDK"
  dotnet_script="$(mktemp)"
  curl -fsSL https://dot.net/v1/dotnet-install.sh -o "$dotnet_script"
  bash "$dotnet_script" --channel 10.0 --install-dir /usr/local/share/dotnet
  ln -sf /usr/local/share/dotnet/dotnet /usr/local/bin/dotnet
  rm -f "$dotnet_script"
}
install_dotnet

# --------------------------------------------------------------- tailscale --

if [[ "$WITH_TAILSCALE" -eq 1 ]]; then
  if ! command -v tailscale >/dev/null 2>&1; then
    echo "==> Installing Tailscale"
    curl -fsSL https://tailscale.com/install.sh | sh
  fi
  if command -v systemctl >/dev/null 2>&1; then
    systemctl enable --now tailscaled >/dev/null 2>&1 || true
  fi
  echo "    Tailscale is installed. Log in with: sudo tailscale up"
fi

# ------------------------------------------------------------------ source --

SCRIPT_PATH="${BASH_SOURCE[0]:-}"
SOURCE_DIR=""
if [[ -n "$SCRIPT_PATH" && -f "$SCRIPT_PATH" ]]; then
  SOURCE_DIR="$(cd "$(dirname "$SCRIPT_PATH")/.." && pwd)"
fi
# Only a real checkout can be pulled later, so only then is the admin update
# card wired up. A scripted install builds from a throwaway clone instead.
IS_CHECKOUT=0
if [[ ! -f "$SOURCE_DIR/Jesty.Music.Api.csproj" ]]; then
  echo "==> Cloning $REPO ($BRANCH)"
  CLONE_DIR="$(mktemp -d)"
  git clone --depth 1 --branch "$BRANCH" "$REPO" "$CLONE_DIR/jesty"
  SOURCE_DIR="$CLONE_DIR/jesty/jesty-server"
else
  IS_CHECKOUT=1
fi

if [[ "$UPDATE" -eq 1 && ! -d "$APP_DIR/publish" ]]; then
  echo "No existing install at $APP_DIR." >&2
  echo "Run the full installer once: sudo $0" >&2
  exit 1
fi

# --------------------------------------------------------------- user/dirs --

echo "==> Creating the service user and directories"
if ! id "$SERVICE_USER" >/dev/null 2>&1; then
  mkdir -p "$DATA_DIR"
  useradd --system --create-home --home-dir "$DATA_DIR" \
    --shell /usr/sbin/nologin "$SERVICE_USER"
fi
mkdir -p "$APP_DIR/publish" "$DATA_DIR/.local/share/jesty" "$MUSIC_DIR"
# Docker's group is root-equivalent, and the API reaches PostgreSQL and MongoDB
# over loopback, so the service account must not keep the socket. Remove the
# membership older installers added.
if getent group docker >/dev/null 2>&1 \
  && id -nG "$SERVICE_USER" 2>/dev/null | tr ' ' '\n' | grep -Fxq docker; then
  gpasswd -d "$SERVICE_USER" docker >/dev/null 2>&1 || true
fi

# -------------------------------------------------------------------- env --

ENV_FILE="$APP_DIR/.env"
if [[ -n "$ENV_SOURCE" ]]; then
  install -m 600 "$ENV_SOURCE" "$ENV_FILE"
elif [[ ! -f "$ENV_FILE" ]]; then
  echo "==> Generating .env"
  umask 077
  printf 'POSTGRES_PASSWORD=%s\nJwt__SigningKey=%s\n' \
    "$(openssl rand -hex 24)" "$(openssl rand -base64 48)" >"$ENV_FILE"
fi
chmod 600 "$ENV_FILE"
# The service reads this file, but only root may write it: a service account that
# could edit it would run arbitrary shell as root the next time the installer
# sources it.
chown "root:$SERVICE_USER" "$ENV_FILE"
chmod 640 "$ENV_FILE"

if grep -q 'replace-with' "$ENV_FILE"; then
  echo "The .env still contains placeholder secrets; replace them first." >&2
  exit 1
fi

# -------------------------------------------------------- update settings --

# Who owns the checkout (and therefore who may pull it). The service runs as a
# separate unprivileged user, so the update check borrows the owner via sudo.
if [[ "$(id -u)" -eq 0 && -n "${SUDO_USER:-}" ]]; then
  REPO_OWNER="$SUDO_USER"
else
  REPO_OWNER="$(id -un)"
fi

# The checkout owner is the source of truth: git refuses to read a repository
# owned by another user ("dubious ownership"), and the updater has to write to
# it. Walk up first, because the installer lives in the monorepo's server folder
# while .git sits at the repository root.
CHECKOUT_ROOT="$SOURCE_DIR"
probe="$SOURCE_DIR"
while [[ "$probe" != "/" && ! -e "$probe/.git" ]]; do
  probe="$(dirname "$probe")"
done
if [[ -e "$probe/.git" ]]; then
  CHECKOUT_ROOT="$probe"
fi
if [[ -e "$CHECKOUT_ROOT/.git" ]]; then
  CHECKOUT_OWNER="$(stat -c '%U' "$CHECKOUT_ROOT/.git" 2>/dev/null || true)"
  if [[ -n "$CHECKOUT_OWNER" ]]; then
    REPO_OWNER="$CHECKOUT_OWNER"
  fi
fi

GIT_BIN="$(command -v git || true)"
SYSTEMCTL_BIN="$(command -v systemctl || echo /usr/bin/systemctl)"

# Auto-update must never execute code from a checkout the login user can edit.
# Keep a separate root-owned clone under the app directory and build/pull only
# from that copy. The operator's checkout is used once to seed the mirror.
UPDATE_SOURCE=""
if [[ "$IS_CHECKOUT" -eq 1 && -n "$GIT_BIN" ]]; then
  UPDATE_SOURCE="$APP_DIR/update-source"
  mkdir -p "$APP_DIR"
  SOURCE_REAL="$(cd "$SOURCE_DIR" && pwd -P)"
  UPDATE_REAL=""
  if [[ -d "$UPDATE_SOURCE" ]]; then
    UPDATE_REAL="$(cd "$UPDATE_SOURCE" && pwd -P)"
  fi
  SOURCE_IS_UPDATE_SOURCE=0
  if [[ -n "$UPDATE_REAL" && ( "$SOURCE_REAL" == "$UPDATE_REAL" || "$SOURCE_REAL" == "$UPDATE_REAL"/* ) ]]; then
    SOURCE_IS_UPDATE_SOURCE=1
  fi
  if [[ "$SOURCE_IS_UPDATE_SOURCE" -eq 0 ]]; then
    echo "==> Creating the root-owned update source"
    remote_url="$("$GIT_BIN" -c safe.directory="$CHECKOUT_ROOT" -C "$CHECKOUT_ROOT" remote get-url origin 2>/dev/null || true)"
    [[ -n "$remote_url" ]] || remote_url="$REPO"
    UPDATE_TMP="${UPDATE_SOURCE}.new.$$"
    rm -rf "$UPDATE_TMP"
    "$GIT_BIN" -c safe.directory="$CHECKOUT_ROOT" clone --quiet --no-hardlinks --branch "$BRANCH" "$CHECKOUT_ROOT" "$UPDATE_TMP"
    "$GIT_BIN" -C "$UPDATE_TMP" remote set-url origin "$remote_url"
    # The mirror is cloned from the local checkout so it can be created without
    # network credentials; record the remote branch so update checks work until
    # the first fetch contact succeeds. The clone holds only committed files.
    "$GIT_BIN" -C "$UPDATE_TMP" update-ref "refs/remotes/origin/$BRANCH" HEAD
    chown -R root:root "$UPDATE_TMP"
    chmod -R go-w "$UPDATE_TMP"
    chmod 755 "$UPDATE_TMP"
    rm -rf "$UPDATE_SOURCE"
    mv "$UPDATE_TMP" "$UPDATE_SOURCE"
  fi
  # Re-check ownership on every install; a hand-edited mirror must not stay writable.
  chown -R root:root "$UPDATE_SOURCE"
  chmod -R go-w "$UPDATE_SOURCE"
  chmod 755 "$UPDATE_SOURCE"
  SOURCE_DIR="$UPDATE_SOURCE/jesty-server"
  CHECKOUT_ROOT="$UPDATE_SOURCE"
  REPO_OWNER="root"
  OWNER_HOME="/root"
fi
GIT_ROOT="$CHECKOUT_ROOT"

shell_quote() {
  printf "'%s'" "$(printf '%s' "$1" | sed "s/'/'\\\\''/g")"
}

# run-server.sh sources this file with /bin/sh, so a value containing spaces (the
# sudo command lines) has to be quoted or the shell runs its words as commands.
upsert_env() {
  local key="$1" value="$2"
  sed -i "/^${key}=/d" "$ENV_FILE" 2>/dev/null || true
  printf '%s=%s\n' "$key" "$(shell_quote "$value")" >>"$ENV_FILE"
}

if [[ "$IS_CHECKOUT" -eq 1 && -n "$GIT_BIN" ]]; then
  upsert_env "Update__SourceDir" "$SOURCE_DIR"
  # The service user asks the root-owned helper for the read-only git queries;
  # the helper fixes the checkout path itself and whitelists the operations.
  upsert_env "Update__GitCommand" "sudo -n $UPDATE_WRAPPER git"
  upsert_env "Update__StartCommand" "sudo -n $SYSTEMCTL_BIN --no-block start jesty-update.service"
  # Also write the checkout path next to the published app, which the API checks
  # when Update__SourceDir is missing from .env.
  printf '%s\n' "$SOURCE_DIR" >"$APP_DIR/source-dir"
  chown "root:$SERVICE_USER" "$APP_DIR/source-dir"
  chmod 640 "$APP_DIR/source-dir"
else
  # Nothing here can be pulled, so leave the admin card unsupported instead of
  # pointing it at a checkout that will be deleted when this run ends.
  sed -i '/^Update__SourceDir=/d;/^Update__GitCommand=/d;/^Update__StartCommand=/d' "$ENV_FILE" 2>/dev/null || true
  rm -f "$APP_DIR/source-dir"
fi

# Git refuses to read a checkout owned by another user. The helper and the
# installer run git as the checkout owner, and the API reads the checkout as the
# service account with HOME=$DATA_DIR, so trust it in every config that can run
# git instead of depending on the service user owning the checkout.
ensure_safe_directory() {
  local config_file="$1"
  [[ -n "$config_file" && -n "$GIT_BIN" ]] || return 0
  mkdir -p "$(dirname "$config_file")"
  for directory in "$GIT_ROOT" "$SOURCE_DIR"; do
    if ! "$GIT_BIN" config --file "$config_file" --get-all safe.directory 2>/dev/null | grep -Fxq "$directory"; then
      "$GIT_BIN" config --file "$config_file" --add safe.directory "$directory"
    fi
  done
}

ensure_safe_directory "$DATA_DIR/.gitconfig"
OWNER_HOME="$(getent passwd "$REPO_OWNER" 2>/dev/null | cut -d: -f6 || true)"
if [[ -n "$OWNER_HOME" && "$OWNER_HOME" != "$DATA_DIR" ]]; then
  ensure_safe_directory "$OWNER_HOME/.gitconfig"
  chown "$REPO_OWNER:$REPO_OWNER" "$OWNER_HOME/.gitconfig" 2>/dev/null || true
fi
if [[ "$REPO_OWNER" != "root" ]]; then
  ensure_safe_directory "/root/.gitconfig"
fi

# ----------------------------------------------------------------- publish --

echo "==> Publishing the API"
# Build into a staging directory while the old build keeps serving. It is
# swapped in right before the restart, so an update only costs a few seconds.
STAGING_DIR="$APP_DIR/publish.new"
rm -rf "$STAGING_DIR"
BUILD_DIR="$(mktemp -d /tmp/jesty-build.XXXXXX)"
rsync -a --exclude bin --exclude obj --exclude .git "$SOURCE_DIR/" "$BUILD_DIR/source/"
(
  # A restrictive umask earlier in the script (used for the secret .env) would
  # leave the published files 0700/0600, which the service user cannot read.
  umask 022
  DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 \
    dotnet publish "$BUILD_DIR/source/Jesty.Music.Api.csproj" \
    -c Release -o "$STAGING_DIR" --nologo
)

install -m 644 "$SOURCE_DIR/docker-compose.yml" "$APP_DIR/docker-compose.yml"
install -m 644 "$SOURCE_DIR/analyze-audio.py" "$STAGING_DIR/analyze-audio.py"
install -m 644 "$SOURCE_DIR/requirements.txt" "$STAGING_DIR/requirements.txt"

# ------------------------------------------------------------- setup + run --

if [[ ! -f "$DATA_DIR/.local/share/jesty/setup.json" ]]; then
  printf '{\n  "mode": "lan",\n  "port": %s\n}\n' "$PORT" \
    >"$DATA_DIR/.local/share/jesty/setup.json"
fi
chmod 600 "$DATA_DIR/.local/share/jesty/setup.json"

cat >"$APP_DIR/run-server.sh" <<WRAPPER
#!/bin/sh
set -eu
set -a
. "$ENV_FILE"
set +a
export ConnectionStrings__Default="Host=127.0.0.1;Port=5432;Database=jesty;Username=jesty;Password=\${POSTGRES_PASSWORD}"
export Music__Root="\${Music__Root:-$MUSIC_DIR}"
export HOME="$DATA_DIR"
export XDG_CACHE_HOME="$DATA_DIR/.cache"
cd "$APP_DIR/publish"
exec "$(command -v dotnet)" Jesty.Music.Api.dll
WRAPPER
chmod 750 "$APP_DIR/run-server.sh"

# Resets one account's password from the server console when it is forgotten.
# It reads the same .env as the service and never starts the web host.
cat >"$APP_DIR/reset-password.sh" <<WRAPPER
#!/bin/sh
set -eu
set -a
. "$ENV_FILE"
set +a
export ConnectionStrings__Default="Host=127.0.0.1;Port=5432;Database=jesty;Username=jesty;Password=\${POSTGRES_PASSWORD}"
export Music__Root="\${Music__Root:-$MUSIC_DIR}"
export HOME="$DATA_DIR"
export XDG_CACHE_HOME="$DATA_DIR/.cache"
cd "$APP_DIR/publish"
exec "$(command -v dotnet)" Jesty.Music.Api.dll --reset-password "\$@"
WRAPPER
chmod 750 "$APP_DIR/reset-password.sh"

# The code and config stay root-owned; the service user only needs to read and
# execute them. The music and cache files live in DATA_DIR, which stays
# writable by the service.
chown -R "root:$SERVICE_USER" "$APP_DIR"
chown -R "$SERVICE_USER:$SERVICE_USER" "$DATA_DIR"
chmod -R go-w "$APP_DIR"
chmod 750 "$APP_DIR"
chmod 750 "$APP_DIR/run-server.sh"
chmod 750 "$APP_DIR/reset-password.sh"
chown "root:$SERVICE_USER" "$ENV_FILE"
chmod 640 "$ENV_FILE"
if [[ -n "$UPDATE_SOURCE" && -d "$UPDATE_SOURCE" ]]; then
  chown -R root:root "$UPDATE_SOURCE"
  chmod -R go-w "$UPDATE_SOURCE"
  chmod 755 "$UPDATE_SOURCE"
fi

echo "==> Stopping any previous Jesty service"
if command -v systemctl >/dev/null 2>&1; then
  systemctl stop jesty.service >/dev/null 2>&1 || true
fi

if command -v ss >/dev/null 2>&1; then
  if ss -ltn 2>/dev/null | sed '1d' | awk '{print $4}' | grep -qE "[:.]${PORT}$"; then
    echo "Port $PORT is already in use by another process:" >&2
    ss -ltnp 2>/dev/null | grep -E "[:.]${PORT} " >&2 || true
    echo "Stop that process (for example 'sudo systemctl stop jesty', or Ctrl+C" >&2
    echo "the terminal running the old server) or rerun with --port <other>." >&2
    # Leave the previous build serving if there is one.
    if [[ -d "$APP_DIR/publish" ]]; then
      systemctl start jesty.service >/dev/null 2>&1 || true
    fi
    exit 1
  fi
fi

echo "==> Swapping in the new build"
rm -rf "$APP_DIR/publish.old"
if [[ -d "$APP_DIR/publish" ]]; then
  mv "$APP_DIR/publish" "$APP_DIR/publish.old"
fi
mv "$STAGING_DIR" "$APP_DIR/publish"
chown -R "root:$SERVICE_USER" "$APP_DIR/publish"
# Readable and traversable by the service user even if the build inherited a
# restrictive umask; go-w then keeps it non-writable for them.
chmod -R a+rX "$APP_DIR/publish"
chmod -R go-w "$APP_DIR/publish"

echo "==> Starting PostgreSQL and MongoDB"
(cd "$APP_DIR" && docker compose up -d --wait db mongo)

# The role password is fixed when the data volume is first initialized, so a .env
# generated (or rotated) later can disagree with it, and every update then ends
# with "password authentication failed" right after the health check.
role_password="$(sed -n 's/^POSTGRES_PASSWORD=//p' "$ENV_FILE" 2>/dev/null | head -n1 | tr -d '\r')"
case "$role_password" in
  \"*\") role_password="${role_password#\"}"; role_password="${role_password%\"}" ;;
  \'*\') role_password="${role_password#\'}"; role_password="${role_password%\'}" ;;
esac
if [[ -z "$role_password" ]]; then
  echo "warning: POSTGRES_PASSWORD is not set in $ENV_FILE; the API will not connect." >&2
else
  echo "==> Synchronizing the PostgreSQL password"
  if ! docker compose -f "$APP_DIR/docker-compose.yml" exec -T db \
      psql -U jesty -d jesty -v pass="$role_password" >/dev/null 2>&1 <<'SQL'
ALTER USER jesty WITH PASSWORD :'pass';
SQL
  then
    echo "warning: could not set the PostgreSQL password; the API may fail to connect." >&2
  fi
fi

if [[ -n "$MUSIC_FROM" ]]; then
  echo "==> Copying music from $MUSIC_FROM"
  rsync -a --exclude '.DS_Store' "$MUSIC_FROM/" "$MUSIC_DIR/"
  chown -R "$SERVICE_USER:$SERVICE_USER" "$MUSIC_DIR"
fi

echo "==> Installing the systemd service"
TAILSCALE_DEP=""
if systemctl list-unit-files 2>/dev/null | grep -q '^tailscaled\.service'; then
  TAILSCALE_DEP="tailscaled.service"
fi
cat >/etc/systemd/system/jesty.service <<UNIT
[Unit]
Description=Jesty music server
After=network-online.target docker.service $TAILSCALE_DEP
Wants=network-online.target docker.service $TAILSCALE_DEP

[Service]
Type=simple
User=$SERVICE_USER
Group=$SERVICE_USER
WorkingDirectory=$APP_DIR
Environment=HOME=$DATA_DIR
ExecStart=$APP_DIR/run-server.sh
Restart=always
RestartSec=3

[Install]
WantedBy=multi-user.target
UNIT

systemctl daemon-reload
systemctl enable jesty.service >/dev/null
# Remembered so the failure message below shows only this start, not the log
# lines left over from earlier crashes.
SERVICE_STARTED_AT="$(date '+%Y-%m-%d %H:%M:%S')"
systemctl restart jesty.service

# The updater runs as its own unit so stopping jesty.service for the rebuild does
# not kill it half way through. It goes through a root-owned helper instead of
# giving the service account sudo rules for git and for the installer itself.
if [[ "$IS_CHECKOUT" -eq 1 && -n "$GIT_BIN" ]]; then
  echo "==> Installing the update helper"
  mkdir -p "${UPDATE_WRAPPER%/*}"
  install -m 0755 -o root -g root "$SOURCE_DIR/scripts/jesty-update.sh" "$UPDATE_WRAPPER"

  conf_tmp="$(mktemp)"
  chmod 600 "$conf_tmp"
  {
    printf 'CHECKOUT=%s\n' "$(shell_quote "$GIT_ROOT")"
    printf 'SOURCE_DIR=%s\n' "$(shell_quote "$SOURCE_DIR")"
    printf 'OWNER=%s\n' "$(shell_quote "$REPO_OWNER")"
    printf 'OWNER_HOME=%s\n' "$(shell_quote "${OWNER_HOME:-/}")"
    printf 'GIT=%s\n' "$(shell_quote "$GIT_BIN")"
    printf 'BRANCH=%s\n' "$(shell_quote "$BRANCH")"
    # The updater must re-run the installer with the same layout, or a custom
    # --dir/--data/--music/--user install silently goes back to the defaults.
    printf 'APP_DIR=%s\n' "$(shell_quote "$APP_DIR")"
    printf 'DATA_DIR=%s\n' "$(shell_quote "$DATA_DIR")"
    printf 'MUSIC_DIR=%s\n' "$(shell_quote "$MUSIC_DIR")"
    printf 'SERVICE_USER=%s\n' "$(shell_quote "$SERVICE_USER")"
  } >"$conf_tmp"
  install -m 0600 -o root -g root "$conf_tmp" "$UPDATE_WRAPPER.conf"
  rm -f "$conf_tmp"

  cat >/etc/systemd/system/jesty-update.service <<UNIT
[Unit]
Description=Jesty server update
After=network-online.target
Wants=network-online.target

[Service]
Type=oneshot
ExecStart=$UPDATE_WRAPPER update
# The rebuild runs dotnet publish on the server; on a small board that easily
# exceeds systemd's 90s default, which would kill the update halfway through.
TimeoutStartSec=0

[Install]
WantedBy=multi-user.target
UNIT

  if [[ "$AUTO_UPDATE" -eq 1 ]]; then
    cat >/etc/systemd/system/jesty-update.timer <<UNIT
[Unit]
Description=Daily Jesty server update

[Timer]
OnCalendar=*-*-* 04:00:00
RandomizedDelaySec=3600
Persistent=true
Unit=jesty-update.service

[Install]
WantedBy=timers.target
UNIT
  else
    rm -f /etc/systemd/system/jesty-update.timer
  fi

  if command -v sudo >/dev/null 2>&1; then
    SUDOERS_FILE=/etc/sudoers.d/jesty-update
    # sudo ignores included files whose names contain a dot, so the backup is inert.
    if [[ -f "$SUDOERS_FILE" ]]; then
      cp -p "$SUDOERS_FILE" "$SUDOERS_FILE.bak"
    fi
    # Validate a temporary file before replacing the live rules, so a typo cannot
    # leave sudo broken on the server.
    SUDOERS_TMP="$(mktemp)"
    {
      echo "$SERVICE_USER ALL=(root) NOPASSWD: $UPDATE_WRAPPER git *"
      echo "$SERVICE_USER ALL=(root) NOPASSWD: $SYSTEMCTL_BIN start jesty-update.service"
      echo "$SERVICE_USER ALL=(root) NOPASSWD: $SYSTEMCTL_BIN --no-block start jesty-update.service"
    } >"$SUDOERS_TMP"
    chmod 440 "$SUDOERS_TMP"
    if command -v visudo >/dev/null 2>&1 && ! visudo -cf "$SUDOERS_TMP" >/dev/null 2>&1; then
      echo "warning: could not validate $SUDOERS_FILE; the admin update button is disabled." >&2
      rm -f "$SUDOERS_TMP" "$SUDOERS_FILE"
    else
      install -m 440 -o root -g root "$SUDOERS_TMP" "$SUDOERS_FILE"
      rm -f "$SUDOERS_TMP"
    fi
  fi
else
  # No checkout means no pull: drop the updater and the rules older installers
  # wrote, so a stale sudo rule cannot outlive the checkout it referred to.
  rm -f /etc/systemd/system/jesty-update.service
  rm -f /etc/systemd/system/jesty-update.timer
  rm -f /etc/sudoers.d/jesty-update
  rm -f "$UPDATE_WRAPPER" "$UPDATE_WRAPPER.conf"
fi

systemctl daemon-reload
if [[ "$IS_CHECKOUT" -eq 1 && -n "$GIT_BIN" ]]; then
  if [[ "$AUTO_UPDATE" -eq 1 ]]; then
    systemctl enable --now jesty-update.timer >/dev/null 2>&1 \
      || echo "warning: could not enable jesty-update.timer" >&2
  else
    systemctl disable --now jesty-update.timer >/dev/null 2>&1 || true
  fi
fi

echo "==> Waiting for the API"
healthy=0
for _ in $(seq 1 60); do
  if curl -fsS "http://127.0.0.1:$PORT/health" >/dev/null 2>&1; then
    healthy=1
    break
  fi
  sleep 1
done
if [[ "$healthy" -ne 1 ]]; then
  echo "The API did not answer. Recent logs:" >&2
  journalctl -u jesty.service --since "$SERVICE_STARTED_AT" -n 60 --no-pager >&2 \
    || journalctl -u jesty.service -n 40 --no-pager >&2 || true
  if [[ -d "$APP_DIR/publish.old" ]]; then
    echo "Rolling back to the previous build." >&2
    systemctl stop jesty.service >/dev/null 2>&1 || true
    rm -rf "$APP_DIR/publish"
    mv "$APP_DIR/publish.old" "$APP_DIR/publish"
    chown -R "root:$SERVICE_USER" "$APP_DIR/publish"
    chmod -R a+rX "$APP_DIR/publish"
    chmod -R go-w "$APP_DIR/publish"
    systemctl start jesty.service >/dev/null 2>&1 || true
  fi
  echo >&2
  echo "If PostgreSQL was created earlier with a different password, update the role:" >&2
  echo "    sudo sed -n 's/^POSTGRES_PASSWORD=//p' $APP_DIR/.env   # copy the value" >&2
  echo "    sudo docker compose -f $APP_DIR/docker-compose.yml exec -T db psql -U jesty -d jesty \\" >&2
  echo "      -c \"ALTER USER jesty WITH PASSWORD '<paste it here>';\"" >&2
  echo "or recreate an empty database: sudo docker compose -f $APP_DIR/docker-compose.yml down -v" >&2
  exit 1
fi

rm -rf "$APP_DIR/publish.old"

if command -v ufw >/dev/null 2>&1 && ufw status 2>/dev/null | grep -q 'Status: active'; then
  ufw allow "$PORT/tcp" >/dev/null 2>&1 || true
fi
if command -v firewall-cmd >/dev/null 2>&1 && firewall-cmd --state >/dev/null 2>&1; then
  firewall-cmd --permanent --add-port="$PORT/tcp" >/dev/null 2>&1 || true
  firewall-cmd --reload >/dev/null 2>&1 || true
fi

if command -v tailscale >/dev/null 2>&1; then
  tailscale set --operator="$SERVICE_USER" >/dev/null 2>&1 || true
fi

echo
echo "Jesty is running on port $PORT."
echo "Create the first administrator from the server itself before exposing the port:"
echo "    http://127.0.0.1:$PORT/ (on this machine)"
echo "For a headless server, use an SSH tunnel and open that same URL locally:"
echo "    ssh -L $PORT:127.0.0.1:$PORT <user>@<server>"
echo "Remote first-run setup is disabled so nobody else can claim the admin role."
echo "Once the administrator exists, the panel is also reachable at:"
ip -4 -o addr show scope global | awk '{print $4}' | cut -d/ -f1 | while read -r addr; do
  echo "    http://$addr:$PORT/"
done
if command -v tailscale >/dev/null 2>&1; then
  ts_ip="$(tailscale ip -4 2>/dev/null | head -n1 || true)"
  if [[ -n "$ts_ip" ]]; then
    echo "    http://$ts_ip:$PORT/ (Tailscale)"
  else
    echo "    Tailscale is installed but not logged in: sudo tailscale up"
  fi
fi
echo
echo "Service:  systemctl status jesty"
echo "Logs:     journalctl -u jesty -f"
echo "Music:    $MUSIC_DIR (copy files here, then run 'scan' in the admin console)"
echo "Config:   $APP_DIR/.env and $DATA_DIR/.local/share/jesty/setup.json"
