#!/usr/bin/env bash
# Pull the latest source and rebuild/restart the server without reinstalling
# packages, Docker or .NET.
#
#   ./scripts/update.sh
#
# Installs made by the current installer hand over to the root-owned
# /usr/local/libexec/jesty-update helper: it pulls as the checkout owner and
# only runs the installer after proving the checkout is a clean copy of the
# branch. Older installs without the helper keep the original path, so the
# script works whether or not the installer has been re-run yet.
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
SOURCE_DIR="$(cd "$SCRIPT_DIR/.." && pwd)"
HELPER=/usr/local/libexec/jesty-update

if [[ -x "$HELPER" ]]; then
  if [[ "$(id -u)" -eq 0 ]]; then
    exec "$HELPER" update
  fi
  if sudo -n -l "$HELPER" update >/dev/null 2>&1; then
    exec sudo -n "$HELPER" update
  fi
fi

# Pull first, then re-exec this script so a pulled update.sh is read fresh by
# bash instead of being replaced while it is running.
if [[ "${JESTY_UPDATE_PULLED:-0}" != "1" ]]; then
  if git -C "$SOURCE_DIR" rev-parse --is-inside-work-tree >/dev/null 2>&1; then
    if [[ "$(id -u)" -eq 0 && -n "${SUDO_USER:-}" ]]; then
      sudo -u "$SUDO_USER" git -C "$SOURCE_DIR" pull --ff-only
    else
      git -C "$SOURCE_DIR" pull --ff-only
    fi
  else
    echo "warning: $SOURCE_DIR is not a git checkout; using the files already here." >&2
  fi

  exec env JESTY_UPDATE_PULLED=1 "$SCRIPT_DIR/update.sh" "$@"
fi

if [[ "$#" -gt 0 ]]; then
  exec sudo "$SOURCE_DIR/scripts/install.sh" --update "$@"
fi

exec sudo "$SOURCE_DIR/scripts/install.sh" --update
