#!/usr/bin/env bash
# Backs up a Jesty install: PostgreSQL, MongoDB, the configuration files and
# (with --with-music) the music folder.
#
#   sudo ./scripts/backup.sh [options]
#
# Options:
#   --dir PATH      Application directory   (default /opt/jesty)
#   --data PATH     Data directory          (default /var/lib/jesty)
#   --music PATH    Music directory         (default <data>/music)
#   --output PATH   Where backups are kept  (default /var/backups/jesty)
#   --with-music    Also copy the music folder (can be large)
#   -h, --help      Show this help
set -euo pipefail

APP_DIR=/opt/jesty
DATA_DIR=/var/lib/jesty
MUSIC_DIR=""
OUTPUT_DIR=/var/backups/jesty
WITH_MUSIC=0

usage() {
  cat <<'EOF'
Usage: sudo ./scripts/backup.sh [options]

  --dir PATH      Application directory   (default /opt/jesty)
  --data PATH     Data directory          (default /var/lib/jesty)
  --music PATH    Music directory         (default <data>/music)
  --output PATH   Where backups are kept  (default /var/backups/jesty)
  --with-music    Also copy the music folder (can be large)
  -h, --help      Show this help
EOF
}

while [[ $# -gt 0 ]]; do
  case "$1" in
    --dir) APP_DIR="${2:?}" ; shift 2 ;;
    --data) DATA_DIR="${2:?}" ; shift 2 ;;
    --music) MUSIC_DIR="${2:?}" ; shift 2 ;;
    --output) OUTPUT_DIR="${2:?}" ; shift 2 ;;
    --with-music) WITH_MUSIC=1 ; shift ;;
    -h | --help) usage ; exit 0 ;;
    *) echo "Unknown option: $1" >&2 ; usage >&2 ; exit 1 ;;
  esac
done

if [[ "$(id -u)" -ne 0 ]]; then
  echo "Run this script with sudo: it reads the service secrets and talks to Docker." >&2
  exit 1
fi

if [[ -z "$MUSIC_DIR" ]]; then
  MUSIC_DIR="$DATA_DIR/music"
fi
ENV_FILE="$APP_DIR/.env"
COMPOSE_FILE="$APP_DIR/docker-compose.yml"
SETUP_FILE="$DATA_DIR/.local/share/jesty/setup.json"

if [[ ! -f "$COMPOSE_FILE" || ! -f "$ENV_FILE" ]]; then
  echo "No Jesty install found in $APP_DIR (expected .env and docker-compose.yml)." >&2
  echo "Pass --dir if it was installed somewhere else." >&2
  exit 1
fi

if ! command -v docker >/dev/null 2>&1; then
  echo "Docker is required to dump the databases." >&2
  exit 1
fi

jesty_compose() {
  (cd "$APP_DIR" && docker compose -f "$COMPOSE_FILE" "$@")
}

stamp="$(date +%Y%m%d-%H%M%S)"
target="$OUTPUT_DIR/jesty-backup-$stamp"
umask 077
mkdir -p "$target"
chmod 700 "$OUTPUT_DIR" "$target"

echo "==> Starting the database containers"
jesty_compose up -d --wait db mongo

echo "==> Dumping PostgreSQL"
jesty_compose exec -T db pg_dump -U jesty -d jesty \
  --clean --if-exists --no-owner --no-privileges \
  | gzip -9 >"$target/postgres.sql.gz"

echo "==> Dumping MongoDB"
if jesty_compose exec -T mongo sh -c 'command -v mongodump >/dev/null 2>&1'; then
  jesty_compose exec -T mongo mongodump --db jesty --archive --gzip \
    >"$target/mongo.archive.gz"
else
  echo "warning: mongodump is missing from the mongo image; logs were not backed up." >&2
fi

echo "==> Copying configuration"
install -m 600 "$ENV_FILE" "$target/env"
if [[ -f "$SETUP_FILE" ]]; then
  install -m 600 "$SETUP_FILE" "$target/setup.json"
fi

if [[ "$WITH_MUSIC" -eq 1 ]]; then
  if [[ -d "$MUSIC_DIR" ]]; then
    echo "==> Copying music from $MUSIC_DIR"
    mkdir -p "$target/music"
    if command -v rsync >/dev/null 2>&1; then
      rsync -a --exclude '.DS_Store' "$MUSIC_DIR/" "$target/music/"
    else
      cp -a "$MUSIC_DIR/." "$target/music/"
    fi
  else
    echo "warning: music directory $MUSIC_DIR does not exist; skipped." >&2
  fi
fi

{
  echo "created=$(date -Iseconds)"
  echo "app_dir=$APP_DIR"
  echo "data_dir=$DATA_DIR"
  echo "music_dir=$MUSIC_DIR"
  echo "with_music=$WITH_MUSIC"
  for file in postgres.sql.gz mongo.archive.gz env setup.json; do
    if [[ -f "$target/$file" ]]; then
      echo "$file=$(wc -c <"$target/$file" | tr -d ' ') bytes"
    fi
  done
} >"$target/backup.txt"

ln -sfn "$(basename "$target")" "$OUTPUT_DIR/latest"

du -sh "$target" 2>/dev/null || true
echo "Backup written to $target"
echo "Restore with: sudo ./scripts/restore.sh --from $target"
