#!/usr/bin/env bash
# Produce the online evaluation tables (and CSV) from the server's listening log.
#
#   ./tools/evaluate/run-online.sh                  # export once, then evaluate all ablations
#   ./tools/evaluate/run-online.sh --refresh        # re-export the snapshot first
#   ./tools/evaluate/run-online.sh --measure both   # discovery + "all" sensitivity
#
# The snapshot is exported once and reused, so rerunning the numbers later does
# not drift as more music is played. Pass --refresh to take a new one (and add
# it to the thesis as the frozen state for that run of experiments).
#
# Connection: --connection, $JESTY_DB, or POSTGRES_PASSWORD from
# /opt/jesty/.env (override the file with $JESTY_ENV_FILE). Run it as the normal
# user, never with sudo: the build would leave root-owned files in runner/obj.
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "$SCRIPT_DIR/../.." && pwd)"
RUNNER_DIR="$REPO_ROOT/tools/evaluate/runner"
RESULTS_DIR="$SCRIPT_DIR/results"
SNAPSHOT="$RESULTS_DIR/snapshot.json"
OUT_BASE="$RESULTS_DIR/online"
CONNECTION="${JESTY_DB:-}"
MEASURE="discovery"
REFRESH=0
PASSTHROUGH=()

usage() {
  cat <<'EOF'
Usage: ./tools/evaluate/run-online.sh [options] [-- <runner options>]

  --connection <cs>    PostgreSQL connection string. Defaults to $JESTY_DB, then
                       to POSTGRES_PASSWORD in /opt/jesty/.env (asking sudo for
                       that one value when the file is not readable).
  --snapshot <file>    Snapshot to read/write (default results/snapshot.json).
  --out <base>         Output base name (default results/online, writes .md/.csv).
  --measure <mode>     discovery (default), all, or both.
  --refresh            Re-export the snapshot from PostgreSQL before evaluating.
  -h, --help           Show this help.

Everything else is passed to the runner, for example:
  --k 10 --min-history 10 --target any --content-mode discovery
EOF
}

while [[ $# -gt 0 ]]; do
  case "$1" in
    --connection)
      CONNECTION="${2:?--connection needs a value}"
      shift 2
      ;;
    --snapshot)
      SNAPSHOT="${2:?--snapshot needs a value}"
      shift 2
      ;;
    --out)
      OUT_BASE="${2:?--out needs a value}"
      shift 2
      ;;
    --measure)
      MEASURE="${2:?--measure needs a value}"
      shift 2
      ;;
    --refresh)
      REFRESH=1
      shift
      ;;
    -h | --help)
      usage
      exit 0
      ;;
    --)
      # Everything after the separator belongs to the runner untouched.
      shift
      if [[ $# -gt 0 ]]; then
        PASSTHROUGH+=("$@")
      fi
      break
      ;;
    *)
      PASSTHROUGH+=("$1")
      shift
      ;;
  esac
done

case "$MEASURE" in
  discovery | all | both) ;;
  *)
    echo "Unknown --measure '$MEASURE'. Use discovery, all or both." >&2
    exit 2
    ;;
esac

# /opt/jesty/.env is 0600 and owned by the service user, so the installing
# human usually cannot read it directly. Ask sudo for just that one value
# instead of running the whole script as root (the build must stay user-owned).
read_env_value() {
  local file="$1"
  local key="$2"
  local pattern="^${key}="
  if [[ -r "$file" ]]; then
    sed -n "/${pattern}/{s/${pattern}//;p;q;}" "$file"
    return 0
  fi
  if command -v sudo >/dev/null 2>&1; then
    if [[ -t 0 ]]; then
      sudo sed -n "/${pattern}/{s/${pattern}//;p;q;}" "$file"
    else
      sudo -n sed -n "/${pattern}/{s/${pattern}//;p;q;}" "$file"
    fi
  fi
}

read_env_password() {
  read_env_value "$1" POSTGRES_PASSWORD
}

if [[ -z "$CONNECTION" ]]; then
  ENV_FILE="${JESTY_ENV_FILE:-/opt/jesty/.env}"
  if [[ -f "$ENV_FILE" ]]; then
    # Prefer the exact string the server itself uses; fall back to building it
    # from the password with the installer's defaults.
    configured="$(read_env_value "$ENV_FILE" ConnectionStrings__Default 2>/dev/null || true)"
    if [[ -n "$configured" ]]; then
      CONNECTION="$configured"
    else
      password="$(read_env_password "$ENV_FILE" 2>/dev/null || true)"
      if [[ -n "$password" ]]; then
        CONNECTION="Host=127.0.0.1;Port=5432;Database=jesty;Username=jesty;Password=$password"
      fi
    fi
  fi
fi

DOTNET="$(command -v dotnet || true)"
if [[ -z "$DOTNET" ]]; then
  echo "dotnet was not found in PATH. Install the .NET 10 SDK first." >&2
  exit 1
fi

mkdir -p "$RESULTS_DIR" "$(dirname "$SNAPSHOT")"

if [[ "$REFRESH" -eq 1 || ! -f "$SNAPSHOT" ]]; then
  if [[ -z "$CONNECTION" ]]; then
    echo "No connection string. Pass --connection, set JESTY_DB, or make" >&2
    echo "/opt/jesty/.env readable so POSTGRES_PASSWORD can be read (the script" >&2
    echo "asks sudo for that one value when the file exists but is not readable)." >&2
    exit 1
  fi
  echo "==> Exporting a snapshot from PostgreSQL to $SNAPSHOT"
  "$DOTNET" run --project "$RUNNER_DIR" -- --connection "$CONNECTION" --export "$SNAPSHOT"
else
  echo "==> Reusing the snapshot at $SNAPSHOT (pass --refresh to re-export)"
fi

run_eval() {
  local measure="$1"
  local suffix="$2"
  echo "==> Evaluating every ablation (measure=$measure)"
  local args=(
    --input "$SNAPSHOT"
    --ablation all
    --measure "$measure"
    --out "${OUT_BASE}${suffix}.md"
    --csv "${OUT_BASE}${suffix}.csv"
  )
  if [[ ${#PASSTHROUGH[@]} -gt 0 ]]; then
    args+=("${PASSTHROUGH[@]}")
  fi
  "$DOTNET" run --project "$RUNNER_DIR" -- "${args[@]}"
}

if [[ "$MEASURE" == "both" ]]; then
  run_eval discovery ""
  run_eval all "-sensitivity"
else
  run_eval "$MEASURE" ""
fi

echo
echo "Wrote:"
ls -1 "${OUT_BASE}"*.md "${OUT_BASE}"*.csv
