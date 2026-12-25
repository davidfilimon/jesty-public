#!/bin/sh
# Radio DJ preflight + Docker installer for Jesty.
#
#   sh scripts/radio-dj-setup.sh [options]
#
# Runs a hardware preflight (RAM, disk, NVIDIA GPU/VRAM, Docker GPU runtime),
# downloads the optional overlay and voice files when missing, starts the
# Chatterbox + Ollama stack and pulls the Ollama model when the machine can
# handle it. Run it from the folder with docker-compose.yml (or from a repo
# checkout).
#
# Options:
#   --check           run the preflight only, change nothing
#   --cpu             force CPU-only Chatterbox
#   --gpu             force CUDA Chatterbox (needs NVIDIA runtime; < 6 GB warns)
#   --force           allow forcing CUDA below 6 GB VRAM
#   --no-llm          skip the Ollama model download (built-in DJ scripts)
#   --with-llm        pull the Ollama model even on a smaller machine
#   --llm-model=NAME  Ollama model to pull (default: llama3.2:3b)
set -eu

REPO="${JESTY_REPO:-davidfilimon/jesty-public}"
REF="${JESTY_REF:-main}"
BASE="https://raw.githubusercontent.com/${REPO}/${REF}"
FORCE_CHECK=0
FORCE_CPU=0
FORCE_GPU=0
FORCE_LOW_VRAM=0
LLM_PREF="auto"
LLM_MODEL="${RADIO_DJ_LLM_MODEL:-}"

for arg in "$@"; do
  case "$arg" in
    --check) FORCE_CHECK=1 ;;
    --cpu) FORCE_CPU=1 ;;
    --gpu) FORCE_GPU=1 ;;
    --force) FORCE_LOW_VRAM=1 ;;
    --no-llm) LLM_PREF="no" ;;
    --with-llm) LLM_PREF="yes" ;;
    --llm-model=*) LLM_MODEL="${arg#*=}" ;;
    --llm-model)
      echo "Use --llm-model=NAME" >&2
      exit 1
      ;;
    -h|--help)
      sed -n '2,19p' "$0" 2>/dev/null || true
      exit 0
      ;;
    *)
      echo "Unknown option: $arg" >&2
      exit 1
      ;;
  esac
done

section() { printf '\n==> %s\n' "$1"; }
ok() { printf '  [ok] %s\n' "$1"; }
warn() { printf '  [warn] %s\n' "$1"; }
fail() { printf '  [fail] %s\n' "$1" >&2; exit 1; }

# Read a key from .env without sourcing the file. Used so a custom low-VRAM
# RADIO_DJ_TTS_IMAGE already configured by the admin is never overwritten.
env_value() {
  KEY="$1"
  [ -f .env ] || return 0
  LINE=$(grep -E "^[[:space:]]*${KEY}=" .env 2>/dev/null | tail -n 1 || true)
  [ -n "$LINE" ] || return 0
  VALUE=${LINE#*=}
  printf '%s' "$VALUE" | tr -d "\"'\r" | sed 's/^[[:space:]]*//;s/[[:space:]]*$//'
}

SCRIPT_DIR=""
if [ -f "$0" ]; then
  SCRIPT_DIR=$(CDPATH= cd -- "$(dirname -- "$0")" 2>/dev/null && pwd || true)
fi
if [ -n "$SCRIPT_DIR" ] && [ -f "$SCRIPT_DIR/../docker-compose.yml" ]; then
  ROOT=$(CDPATH= cd -- "$SCRIPT_DIR/.." && pwd)
else
  ROOT=$(pwd)
fi
if [ ! -f "$ROOT/docker-compose.yml" ]; then
  fail "Could not find docker-compose.yml. Run this from the Jesty stack directory (or a repo checkout)."
fi
cd "$ROOT"

if [ -z "$LLM_MODEL" ]; then
  LLM_MODEL=$(env_value RADIO_DJ_LLM_MODEL)
fi
if [ -z "$LLM_MODEL" ]; then
  LLM_MODEL="llama3.2:3b"
fi

if ! command -v docker >/dev/null 2>&1; then
  fail "Docker is not installed."
fi

if docker compose version >/dev/null 2>&1; then
  COMPOSE="docker compose"
elif command -v docker-compose >/dev/null 2>&1; then
  COMPOSE="docker-compose"
else
  fail "Docker Compose is not installed."
fi

section "Radio DJ preflight"

TOTAL_RAM_MB=0
if [ -r /proc/meminfo ]; then
  TOTAL_RAM_MB=$(awk '/^MemTotal:/ {print int($2 / 1024)}' /proc/meminfo 2>/dev/null || echo 0)
elif command -v sysctl >/dev/null 2>&1; then
  TOTAL_RAM_MB=$(sysctl -n hw.memsize 2>/dev/null | awk '{print int($1 / 1048576)}' || echo 0)
fi
[ -n "$TOTAL_RAM_MB" ] || TOTAL_RAM_MB=0

DISK_FREE_GB=$(df -Pk "$ROOT" 2>/dev/null | awk 'NR == 2 {print int($4 / 1048576)}' || echo 0)
[ -n "$DISK_FREE_GB" ] || DISK_FREE_GB=0

if [ "$TOTAL_RAM_MB" -gt 0 ]; then
  RAM_GB=$(awk -v mb="$TOTAL_RAM_MB" 'BEGIN { printf "%.1f", mb / 1024 }')
  printf '  RAM: %s GB\n' "$RAM_GB"
else
  echo "  RAM: unknown"
fi
printf '  Free disk: %s GB\n' "$DISK_FREE_GB"

GPU_NAME=""
GPU_VRAM_MB=0
if command -v nvidia-smi >/dev/null 2>&1; then
  GPU_LINE=$(nvidia-smi --query-gpu=name,memory.total --format=csv,noheader,nounits 2>/dev/null | head -n 1 || true)
  if [ -n "$GPU_LINE" ]; then
    GPU_NAME=$(printf '%s' "$GPU_LINE" | cut -d',' -f1 | sed 's/^ *//;s/ *$//')
    GPU_VRAM_MB=$(printf '%s' "$GPU_LINE" | cut -d',' -f2 | tr -dc '0-9')
    [ -n "$GPU_VRAM_MB" ] || GPU_VRAM_MB=0
  fi
fi
if [ "$GPU_VRAM_MB" -gt 0 ]; then
  printf '  GPU: %s (%s MB VRAM)\n' "$GPU_NAME" "$GPU_VRAM_MB"
else
  echo "  GPU: none detected"
fi

NVIDIA_DOCKER=0
if [ "$GPU_VRAM_MB" -gt 0 ]; then
  if docker info --format '{{json .Runtimes}}' 2>/dev/null | grep -q 'nvidia'; then
    NVIDIA_DOCKER=1
  fi
fi

TTS_MODE="cpu"
GPU_MODE="none"
if [ "$FORCE_CPU" -eq 1 ]; then
  echo "  TTS mode: CPU (forced with --cpu)"
elif [ "$GPU_VRAM_MB" -le 0 ]; then
  if [ "$FORCE_GPU" -eq 1 ]; then
    fail "No NVIDIA GPU detected, cannot use --gpu. Use --cpu or install the NVIDIA driver."
  fi
  echo "  TTS mode: CPU (no NVIDIA GPU detected)"
elif [ "$NVIDIA_DOCKER" -ne 1 ]; then
  echo "  Docker NVIDIA runtime: not detected"
  if [ "$FORCE_GPU" -eq 1 ]; then
    fail "Docker cannot use the NVIDIA GPU. Install nvidia-container-toolkit, restart Docker, then retry (or use --cpu)."
  fi
  warn "GPU found but Docker's NVIDIA runtime is missing; falling back to CPU. Install nvidia-container-toolkit to use CUDA."
  echo "  TTS mode: CPU"
elif [ "$GPU_VRAM_MB" -ge 10240 ]; then
  echo "  Docker NVIDIA runtime: available"
  GPU_MODE="both"
  TTS_MODE="gpu"
  echo "  TTS mode: CUDA (Chatterbox on GPU, Ollama on GPU)"
elif [ "$GPU_VRAM_MB" -ge 6000 ]; then
  echo "  Docker NVIDIA runtime: available"
  GPU_MODE="tts"
  TTS_MODE="gpu"
  echo "  TTS mode: CUDA (Chatterbox on GPU, Ollama on CPU)"
elif [ "$FORCE_GPU" -eq 1 ] && [ "$FORCE_LOW_VRAM" -eq 1 ]; then
  echo "  Docker NVIDIA runtime: available"
  GPU_MODE="tts"
  TTS_MODE="gpu"
  warn "Forcing CUDA on ${GPU_VRAM_MB} MB VRAM. Below 6 GB the standard image may OOM; a low-VRAM patched Chatterbox image is usually required."
  echo "  TTS mode: CUDA (forced on low VRAM)"
elif [ "$FORCE_GPU" -eq 1 ]; then
  fail "Only ${GPU_VRAM_MB} MB VRAM detected. Below 6 GB the standard CUDA image may OOM; use --cpu, or --gpu --force if you have a low-VRAM patched image."
else
  warn "Only ${GPU_VRAM_MB} MB VRAM: below 6 GB the standard CUDA Chatterbox image may OOM. Using CPU-only; pass --gpu --force if you have a low-VRAM patched image."
  echo "  TTS mode: CPU"
fi

if [ "$TTS_MODE" = "cpu" ]; then
  warn "CPU-only synthesis is slow (tens of seconds per break, plus a one-time model download)."
fi

if [ "$DISK_FREE_GB" -lt 8 ]; then
  fail "Not enough free disk space (need about 8 GB for images and first-run weights)."
fi

INSTALL_LLM=0
LLM_REASON=""
if [ "$LLM_PREF" = "no" ]; then
  LLM_REASON="skipped with --no-llm"
elif [ "$LLM_PREF" = "yes" ]; then
  INSTALL_LLM=1
  LLM_REASON="enabled with --with-llm (${LLM_MODEL})"
elif [ "$TOTAL_RAM_MB" -gt 0 ] && [ "$TOTAL_RAM_MB" -lt 8192 ]; then
  LLM_REASON="skipped: less than 8 GB RAM (built-in scripts will be used)"
elif [ "$DISK_FREE_GB" -lt 10 ]; then
  LLM_REASON="skipped: less than 10 GB free disk (built-in scripts will be used)"
else
  INSTALL_LLM=1
  LLM_REASON="enabled (${LLM_MODEL})"
fi
echo "  LLM scripts: $LLM_REASON"

if [ "$TOTAL_RAM_MB" -gt 0 ] && [ "$TOTAL_RAM_MB" -lt 4096 ]; then
  fail "At least 4 GB RAM is required (8 GB recommended for Radio DJ with Ollama)."
elif [ "$TOTAL_RAM_MB" -gt 0 ] && [ "$TOTAL_RAM_MB" -lt 8192 ]; then
  warn "Less than 8 GB RAM: CPU TTS plus Ollama can be tight. Consider --no-llm or --llm-model=llama3.2:1b."
fi

if [ -f docker-compose.radio-dj.yml ]; then
  echo "  Overlay: present"
else
  echo "  Overlay: missing (will be downloaded)"
fi
if [ -f radio-dj-voices/jesty-dj.wav ] && [ -f radio-dj-voices/voices.json ] && [ -f radio-dj-voices/idle-proxy.py ]; then
  echo "  Voice & idle-sleep files: present"
else
  echo "  Voice & idle-sleep files: missing (will be downloaded)"
fi

if [ "$FORCE_CHECK" -eq 1 ]; then
  echo
  echo "Preflight complete; no changes made (--check)."
  exit 0
fi

if [ ! -f .env ]; then
  fail ".env is missing in $ROOT. Run scripts/docker-setup.sh first (or create .env)."
fi

section "Preparing Radio DJ files"
if [ ! -f docker-compose.radio-dj.yml ]; then
  echo "  Downloading docker-compose.radio-dj.yml"
  curl -fsSL "$BASE/docker-compose.radio-dj.yml" -o docker-compose.radio-dj.yml \
    || fail "Could not download docker-compose.radio-dj.yml."
fi
mkdir -p radio-dj-voices
if [ ! -f radio-dj-voices/jesty-dj.wav ]; then
  echo "  Downloading default voice (radio-dj-voices/jesty-dj.wav)"
  curl -fsSL "$BASE/radio-dj-voices/jesty-dj.wav" -o radio-dj-voices/jesty-dj.wav \
    || fail "Could not download radio-dj-voices/jesty-dj.wav."
fi
if [ ! -f radio-dj-voices/voices.json ]; then
  echo "  Downloading radio-dj-voices/voices.json"
  curl -fsSL "$BASE/radio-dj-voices/voices.json" -o radio-dj-voices/voices.json \
    || fail "Could not download radio-dj-voices/voices.json."
fi
if [ ! -f radio-dj-voices/idle-proxy.py ]; then
  echo "  Downloading idle-sleep proxy (radio-dj-voices/idle-proxy.py)"
  curl -fsSL "$BASE/radio-dj-voices/idle-proxy.py" -o radio-dj-voices/idle-proxy.py \
    || fail "Could not download radio-dj-voices/idle-proxy.py."
fi
chmod +x radio-dj-voices/idle-proxy.py

ENV_TTS_IMAGE="${RADIO_DJ_TTS_IMAGE:-$(env_value RADIO_DJ_TTS_IMAGE)}"
ENV_TTS_DEVICE="${RADIO_DJ_TTS_DEVICE:-$(env_value RADIO_DJ_TTS_DEVICE)}"
ENV_LLM_URL="${RADIO_DJ_LLM_URL:-$(env_value RADIO_DJ_LLM_URL)}"
DEFAULT_CPU_IMAGE="ghcr.io/doguitar/chatterbox-tts-openai:cpu"
DEFAULT_GPU_IMAGE="ghcr.io/doguitar/chatterbox-tts-openai:cuda"

TTS_IMAGE=""
TTS_DEVICE=""
if [ "$GPU_MODE" != "none" ]; then
  if [ -n "$ENV_TTS_IMAGE" ] && [ "$ENV_TTS_IMAGE" != "$DEFAULT_CPU_IMAGE" ]; then
    TTS_IMAGE="$ENV_TTS_IMAGE"
    echo "  Using RADIO_DJ_TTS_IMAGE from .env: $TTS_IMAGE"
  else
    TTS_IMAGE="$DEFAULT_GPU_IMAGE"
  fi
  if [ -n "$ENV_TTS_DEVICE" ] && [ "$ENV_TTS_DEVICE" != "cpu" ]; then
    TTS_DEVICE="$ENV_TTS_DEVICE"
  else
    TTS_DEVICE="cuda:0"
  fi
fi

CLEAR_LLM_URL=0
if [ "$INSTALL_LLM" -ne 1 ] && [ -z "$ENV_LLM_URL" ]; then
  CLEAR_LLM_URL=1
fi

NEED_APP_OVERRIDE=0
if [ "$INSTALL_LLM" -eq 1 ] || [ "$CLEAR_LLM_URL" -eq 1 ]; then
  NEED_APP_OVERRIDE=1
fi
OVERRIDE_FILE="radio-dj-gpu-override.yml"
GPU_OVERRIDE=""
if [ "$GPU_MODE" != "none" ] || [ "$NEED_APP_OVERRIDE" -eq 1 ]; then
  section "Writing local override"
  cat > "$OVERRIDE_FILE" <<'YAML'
services:
YAML
  if [ "$NEED_APP_OVERRIDE" -eq 1 ] || [ "$GPU_MODE" != "none" ]; then
    cat >> "$OVERRIDE_FILE" <<'YAML'
  app:
YAML
    if [ "$NEED_APP_OVERRIDE" -eq 1 ]; then
      cat >> "$OVERRIDE_FILE" <<'YAML'
    environment:
YAML
      if [ "$INSTALL_LLM" -eq 1 ]; then
        printf '      RadioDj__LlmModel: "%s"\n' "$LLM_MODEL" >> "$OVERRIDE_FILE"
      fi
      if [ "$CLEAR_LLM_URL" -eq 1 ]; then
        printf '      RadioDj__LlmUrl: ""\n' >> "$OVERRIDE_FILE"
      fi
      if [ "$INSTALL_LLM" -eq 1 ]; then
        echo "  LLM model persisted: $LLM_MODEL"
      fi
    fi
    if [ "$GPU_MODE" != "none" ]; then
      cat >> "$OVERRIDE_FILE" <<'YAML'
    # Lets the admin dashboard read live GPU utilization through NVML.
    deploy:
      resources:
        reservations:
          devices:
            - driver: nvidia
              count: all
              capabilities: [gpu]
YAML
    fi
  fi
  if [ "$GPU_MODE" != "none" ]; then
    cat >> "$OVERRIDE_FILE" <<YAML
  chatterbox:
    image: ${TTS_IMAGE}
    environment:
      TTS_DEVICE: ${TTS_DEVICE}
    deploy:
      resources:
        reservations:
          devices:
            - driver: nvidia
              count: all
              capabilities: [gpu]
YAML
    if [ "$GPU_MODE" = "both" ]; then
      cat >> "$OVERRIDE_FILE" <<'YAML'
  ollama:
    deploy:
      resources:
        reservations:
          devices:
            - driver: nvidia
              count: all
              capabilities: [gpu]
YAML
    fi
    echo "  TTS image persisted: $TTS_IMAGE"
    echo "  TTS device persisted: $TTS_DEVICE"
  fi
  if [ "$CLEAR_LLM_URL" -eq 1 ]; then
    echo "  LLM disabled for app (built-in scripts only)"
  fi
  GPU_OVERRIDE="$OVERRIDE_FILE"
  echo "  Wrote $GPU_OVERRIDE"
else
  rm -f "$OVERRIDE_FILE"
fi

COMPOSE_BASE="$COMPOSE -f docker-compose.yml -f docker-compose.radio-dj.yml"
if [ -n "$GPU_OVERRIDE" ]; then
  COMPOSE_BASE="$COMPOSE_BASE -f $GPU_OVERRIDE"
fi
run_compose() {
  # shellcheck disable=SC2086
  $COMPOSE_BASE "$@"
}

section "Starting the Radio DJ stack"
echo "  Pulling images (this can take a few minutes)…"
run_compose pull
echo "  Starting containers…"
run_compose up -d

if [ "$INSTALL_LLM" -eq 1 ]; then
  section "Pulling Ollama model ${LLM_MODEL}"
  ATTEMPT=1
  while [ "$ATTEMPT" -le 15 ]; do
    if run_compose exec -T ollama ollama pull "$LLM_MODEL"; then
      break
    fi
    if [ "$ATTEMPT" -eq 15 ]; then
      warn "Could not pull ${LLM_MODEL}. Radio DJ still works with built-in scripts."
    else
      sleep 2
    fi
    ATTEMPT=$((ATTEMPT + 1))
  done
else
  echo
  echo "Skipping Ollama model: $LLM_REASON"
fi

section "Checking the voice server"
TTS_READY=0
ATTEMPT=1
while [ "$ATTEMPT" -le 10 ]; do
  for PATH_NAME in /health /v1/models /api/model-info; do
    if run_compose exec -T app curl -fsS --max-time 3 "http://chatterbox:8004${PATH_NAME}" >/dev/null 2>&1; then
      TTS_READY=1
      break
    fi
  done
  if [ "$TTS_READY" -eq 1 ]; then
    break
  fi
  sleep 2
  ATTEMPT=$((ATTEMPT + 1))
done
if [ "$TTS_READY" -eq 1 ]; then
  ok "Voice server is reachable."
else
  warn "Voice server is still starting (first synthesis downloads weights). Use Check again in Admin -> Setup -> Radio DJ."
fi

printf '\nRadio DJ setup finished.\n'
printf '  - Open Admin -> Setup -> Radio DJ and press Preview voice.\n'
printf '  - The first synthesis downloads the Chatterbox weights into jesty-chatterbox-hf.\n'
if [ -n "$GPU_OVERRIDE" ]; then
  printf '  - Local settings are stored in %s; include -f %s when running compose manually.\n' "$GPU_OVERRIDE" "$GPU_OVERRIDE"
fi
if [ "$TTS_MODE" = "cpu" ]; then
  printf '  - CPU mode: generation is slower; the overlay raises the Voice/LLM timeout to 90 s.\n'
fi
if [ "$INSTALL_LLM" -ne 1 ]; then
  if [ "$CLEAR_LLM_URL" -eq 1 ]; then
    printf '  - Ollama model was skipped; Radio DJ uses built-in scripts.\n'
    printf '    To enable AI scripts later, run: sh scripts/radio-dj-setup.sh --with-llm\n'
  else
    printf '  - Ollama model was skipped; keeping RADIO_DJ_LLM_URL from .env.\n'
  fi
fi
