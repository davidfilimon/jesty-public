#!/bin/sh
# One-command Docker setup for Jesty.
#
#   curl -fsSL https://raw.githubusercontent.com/davidfilimon/jesty-public/main/scripts/docker-setup.sh | sh
#
# Runs inside a checkout (leaves it in place) or in a fresh directory, where it
# creates ./jesty, downloads docker-compose.yml, generates .env with random
# secrets once, then pulls and starts the stack. An existing .env is never
# overwritten.
#
# Pass --with-radio-dj to also run the optional Radio DJ preflight/installer
# (Chatterbox voice + optional Ollama model). Extra options are passed through:
# --cpu, --gpu, --no-llm, --with-llm, --llm-model=NAME.
set -eu

WITH_RADIO_DJ=0
DJ_ARGS=""
for arg in "$@"; do
  case "$arg" in
    --with-radio-dj) WITH_RADIO_DJ=1 ;;
    --cpu|--gpu|--force|--no-llm|--with-llm|--llm-model=*) DJ_ARGS="$DJ_ARGS $arg" ;;
    -h|--help)
      echo "Usage: $0 [--with-radio-dj] [--cpu|--gpu] [--no-llm|--with-llm] [--llm-model=NAME]"
      exit 0
      ;;
    *)
      echo "Unknown option: $arg (try --help)" >&2
      exit 1
      ;;
  esac
done

REPO="${JESTY_REPO:-davidfilimon/jesty-public}"
REF="${JESTY_REF:-main}"
BASE="https://raw.githubusercontent.com/${REPO}/${REF}"

random_hex() {
  if command -v openssl >/dev/null 2>&1; then
    openssl rand -hex "$1"
  else
    od -An -N "$1" -tx1 /dev/urandom | tr -d ' \n'
  fi
}

if [ -f docker-compose.yml ]; then
  echo "==> Using the current directory: $(pwd)"
else
  mkdir -p jesty
  cd jesty
  echo "==> Using $(pwd)"
fi

if [ ! -f docker-compose.yml ]; then
  echo "==> Downloading docker-compose.yml"
  curl -fsSL "$BASE/docker-compose.yml" -o docker-compose.yml
fi

if [ ! -f .env ]; then
  echo "==> Generating .env with random secrets"
  (
    umask 077
    cat > .env <<EOF
POSTGRES_PASSWORD=$(random_hex 16)
JWT_SIGNING_KEY=$(random_hex 32)
WATCHTOWER_TOKEN=$(random_hex 24)
# Bind to localhost by default. Set JESTY_BIND=0.0.0.0 only on a trusted LAN.
JESTY_BIND=127.0.0.1
JESTY_PORT=5080
# Docker bridge makes the host browser look remote; this stays safe while bound to loopback.
JESTY_ALLOW_REMOTE_FIRST_ADMIN=true
EOF
  )
  chmod 600 .env
else
  echo "==> Keeping existing .env"
fi

mkdir -p music

if docker compose version >/dev/null 2>&1; then
  COMPOSE="docker compose"
elif command -v docker-compose >/dev/null 2>&1; then
  COMPOSE="docker-compose"
else
  echo "Docker Compose is not installed. Install Docker (with the compose plugin) and run this script again." >&2
  exit 1
fi

if [ "$WITH_RADIO_DJ" -eq 1 ]; then
  echo "==> Setting up Radio DJ"
  if [ -f scripts/radio-dj-setup.sh ]; then
    DJ_SCRIPT="scripts/radio-dj-setup.sh"
  else
    DJ_SCRIPT="./radio-dj-setup.sh"
    echo "==> Downloading Radio DJ setup script"
    curl -fsSL "$BASE/scripts/radio-dj-setup.sh" -o "$DJ_SCRIPT"
    chmod +x "$DJ_SCRIPT"
  fi
  # shellcheck disable=SC2086
  sh "$DJ_SCRIPT" $DJ_ARGS
else
  echo "==> Pulling images"
  $COMPOSE pull
  echo "==> Starting Jesty"
  $COMPOSE up -d
fi

PORT="$(sed -n 's/^JESTY_PORT=//p' .env 2>/dev/null | tail -n 1 | tr -d "\"'\r")"
[ -n "$PORT" ] || PORT=5080
echo
echo "Jesty is starting at http://localhost:${PORT}"
echo "Create the first administrator from this machine. To expose Jesty on your LAN,"
echo "set JESTY_BIND=0.0.0.0 in .env and set JESTY_ALLOW_REMOTE_FIRST_ADMIN=false before creating the first account."
