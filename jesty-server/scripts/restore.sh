#!/usr/bin/env bash
# Restores a backup made by backup.sh: PostgreSQL, MongoDB, the configuration
# files and (with --restore-music) the music folder. Stops jesty.service for
# the duration and starts it again when it was running.
#
#   sudo ./scripts/restore.sh --from /var/backups/jesty/jesty-backup-...
#
# Options:
#   --from PATH      Backup directory to restore (required)
#   --dir PATH       Application directory   (default /opt/jesty)
#   --data PATH      Data directory          (default /var/lib/jesty)
#   --music PATH     Music directory         (default <data>/music)
#   --user NAME      Service user            (default jesty)
#   --restore-music  Also restore the music folder if the backup has one
#   --skip-config    Do not overwrite .env and setup.json
#   -h, --help       Show this help
set -euo pipefail

FROM=""
APP_DIR=/opt/jesty
DATA_DIR=/var/lib/jesty
MUSIC_DIR=""
SERVICE_USER=jesty
RESTORE_MUSIC=0
SKIP_CONFIG=0

usage() {
  cat <<'EOF'
Usage: sudo ./scripts/restore.sh --from PATH [options]

  --from PATH      Backup directory to restore (required)
  --dir PATH       Application directory   (default /opt/jesty)
  --data PATH      Data directory          (default /var/lib/jesty)
  --music PATH     Music directory         (default <data>/music)
  --user NAME      Service user            (default jesty)
  --restore-music  Also restore the music folder if the backup has one
  --skip-config    Do not overwrite .env and setup.json
  -h, --help       Show this help
EOF
}

while [[ $# -gt 0 ]]; do
  case "$1" in
    --from) FROM="${2:?}" ; shift 2 ;;
    --dir) APP_DIR="${2:?}" ; shift 2 ;;
    --data) DATA_DIR="${2:?}" ; shift 2 ;;
    --music) MUSIC_DIR="${2:?}" ; shift 2 ;;
    --user) SERVICE_USER="${2:?}" ; shift 2 ;;
    --restore-music) RESTORE_MUSIC=1 ; shift ;;
    --skip-config) SKIP_CONFIG=1 ; shift ;;
    -h | --help) usage ; exit 0 ;;
    *) echo "Unknown option: $1" >&2 ; usage >&2 ; exit 1 ;;
  esac
done

if [[ -z "$FROM" ]]; then
  usage >&2
  exit 1
fi

if [[ "$(id -u)" -ne 0 ]]; then
  echo "Run this script with sudo: it restores service secrets and talks to Docker." >&2
  exit 1
fi

if [[ ! -d "$FROM" ]]; then
  echo "Backup directory $FROM does not exist." >&2
  exit 1
fi
FROM="$(cd "$FROM" && pwd)"

if [[ ! -f "$FROM/postgres.sql.gz" ]]; then
  echo "$FROM does not look like a Jesty backup (postgres.sql.gz is missing)." >&2
  exit 1
fi

if [[ -z "$MUSIC_DIR" ]]; then
  MUSIC_DIR="$DATA_DIR/music"
fi
ENV_FILE="$APP_DIR/.env"
COMPOSE_FILE="$APP_DIR/docker-compose.yml"
SETUP_FILE="$DATA_DIR/.local/share/jesty/setup.json"

if [[ ! -f "$COMPOSE_FILE" ]]; then
  echo "No Jesty install found in $APP_DIR (expected docker-compose.yml)." >&2
  echo "Run the installer once first, then restore the backup into it." >&2
  exit 1
fi

if ! command -v docker >/dev/null 2>&1; then
  echo "Docker is required to restore the databases." >&2
  exit 1
fi

jesty_compose() {
  (cd "$APP_DIR" && docker compose -f "$COMPOSE_FILE" "$@")
}

SERVICE_WAS_ACTIVE=0
if command -v systemctl >/dev/null 2>&1 && systemctl is-active --quiet jesty.service; then
  SERVICE_WAS_ACTIVE=1
  echo "==> Stopping jesty.service"
  systemctl stop jesty.service
fi

restart_service() {
  if [[ "$SERVICE_WAS_ACTIVE" -eq 1 ]]; then
    echo "==> Starting jesty.service"
    systemctl start jesty.service || true
  fi
}
trap restart_service EXIT

if [[ "$SKIP_CONFIG" -eq 0 ]]; then
  if [[ -f "$FROM/env" ]]; then
    echo "==> Restoring .env"
    install -d -m 750 "$APP_DIR"
    install -m 600 "$FROM/env" "$ENV_FILE"
    chown "root:$SERVICE_USER" "$ENV_FILE"
    chmod 640 "$ENV_FILE"
  fi
  if [[ -f "$FROM/setup.json" ]]; then
    echo "==> Restoring setup.json"
    install -d -o "$SERVICE_USER" -g "$SERVICE_USER" -m 755 "$(dirname "$SETUP_FILE")"
    install -m 600 -o "$SERVICE_USER" -g "$SERVICE_USER" \
      "$FROM/setup.json" "$SETUP_FILE"
  fi
fi

if [[ ! -f "$ENV_FILE" ]]; then
  echo "$ENV_FILE is missing; restore the configuration first or pass a backup that has one." >&2
  exit 1
fi

echo "==> Starting the database containers"
jesty_compose up -d --wait db mongo

# The role password is fixed when the data volume is first initialized, so a
# backup restored onto a fresh server carries a different .env than the one the
# volume was created with. Sync the role to the restored .env like install.sh.
role_password="$(sed -n 's/^POSTGRES_PASSWORD=//p' "$ENV_FILE" 2>/dev/null | head -n1)"
if [[ -n "$role_password" ]]; then
  echo "==> Synchronizing the PostgreSQL password"
  jesty_compose exec -T db psql -U jesty -d jesty -v pass="$role_password" >/dev/null <<'SQL'
ALTER USER jesty WITH PASSWORD :'pass';
SQL
fi

echo "==> Restoring PostgreSQL"
gzip -dc "$FROM/postgres.sql.gz" \
  | jesty_compose exec -T db psql -q -v ON_ERROR_STOP=1 -U jesty -d jesty

if [[ -f "$FROM/mongo.archive.gz" ]]; then
  echo "==> Restoring MongoDB"
  if jesty_compose exec -T mongo sh -c 'command -v mongorestore >/dev/null 2>&1'; then
    jesty_compose exec -T mongo mongorestore --archive --gzip --drop \
      <"$FROM/mongo.archive.gz"
  else
    echo "warning: mongorestore is missing from the mongo image; logs were not restored." >&2
  fi
fi

if [[ "$RESTORE_MUSIC" -eq 1 ]]; then
  if [[ ! -d "$FROM/music" ]]; then
    echo "$FROM/music is missing; this backup was made without --with-music." >&2
    exit 1
  fi
  echo "==> Restoring music into $MUSIC_DIR"
  mkdir -p "$MUSIC_DIR"
  if command -v rsync >/dev/null 2>&1; then
    rsync -a --exclude '.DS_Store' "$FROM/music/" "$MUSIC_DIR/"
  else
    cp -a "$FROM/music/." "$MUSIC_DIR/"
  fi
  chown -R "$SERVICE_USER:$SERVICE_USER" "$MUSIC_DIR"
fi

echo "Restore finished from $FROM"
if [[ "$SERVICE_WAS_ACTIVE" -eq 0 ]]; then
  echo "jesty.service was not running before the restore; start it with: systemctl start jesty"
fi
