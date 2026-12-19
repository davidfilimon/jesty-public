#!/bin/bash
# Root-owned helper behind the "Server update" card.
#
# install.sh copies this file to /usr/local/libexec/jesty-update (root:root,
# 0755) and writes /usr/local/libexec/jesty-update.conf with the root-owned
# mirror checkout it should use. Hand edits to the installed copy are overwritten.
#
# It exists so the API never gets a sudo rule for git or for the installer
# itself: the service account can only ask for a fixed set of read-only git
# queries, and the update path only runs the installer after the checkout is
# proven to be a clean, fast-forwarded copy of the branch.
set -euo pipefail

CONF=/usr/local/libexec/jesty-update.conf
if [[ ! -f "$CONF" ]]; then
  echo "jesty-update: $CONF is missing; re-run scripts/install.sh" >&2
  exit 1
fi

# shellcheck source=/dev/null
. "$CONF"

: "${CHECKOUT:?}" "${SOURCE_DIR:?}" "${OWNER:?}" "${OWNER_HOME:?}" "${GIT:?}" "${BRANCH:?}"

die() {
  echo "jesty-update: $*" >&2
  exit 1
}

# The update source must live in a root-owned, non-writable tree. Otherwise the
# login user could replace install.sh or a git hook and the root service would
# execute arbitrary code on the next update.
ensure_root_owned_source() {
  if [[ "$OWNER" != "root" ]]; then
    die "the update source must be owned by root; re-run scripts/install.sh"
  fi

  local path mode owner
  for path in "$CHECKOUT" "$SOURCE_DIR" "$SOURCE_DIR/scripts/install.sh"; do
    [[ -e "$path" ]] || die "$path is missing"
    owner="$(stat -c '%U' "$path" 2>/dev/null || true)"
    [[ "$owner" == "root" ]] || die "$path must be owned by root, not '$owner'"
    mode="$(stat -c '%a' "$path" 2>/dev/null || true)"
    [[ -n "$mode" ]] || die "could not read the mode of $path"
    if (( (8#${mode} & 8#022) != 0 )); then
      die "$path must not be writable by group or others"
    fi
  done

  local bad
  bad="$(find "$CHECKOUT" -xdev \( ! -user root -o -perm /022 \) -print -quit 2>/dev/null || true)"
  if [[ -n "$bad" ]]; then
    die "the update source contains a non-root or writable entry: $bad"
  fi
}

# Git runs as root on the root-owned mirror; the operator's checkout is never
# touched or executed by this service.
git_root() {
  env HOME="$OWNER_HOME" GIT_TERMINAL_PROMPT=0 "$GIT" \
    -c safe.directory="$CHECKOUT" -c safe.directory="$SOURCE_DIR" \
    -C "$SOURCE_DIR" "$@"
}

ensure_root_owned_source

case "${1:-}" in
  git)
    shift
    # The API appends its own -c/-C pairs. Drop them and use the trusted
    # checkout below, so a caller can neither point git elsewhere nor inject
    # configuration such as core.pager or core.fsmonitor.
    while [[ $# -gt 0 ]]; do
      case "$1" in
        -c | -C) shift 2 ;;
        *) break ;;
      esac
    done
    case "$*" in
      "rev-parse --abbrev-ref HEAD" | "rev-parse --short HEAD" | \
        "rev-parse --short @{u}" | "fetch --quiet --prune") ;;
      *) die "refused an unsupported git operation" ;;
    esac
    git_root "$@"
    ;;

  update)
    shift
    [[ $# -eq 0 ]] || die "update takes no arguments"

    if [[ ! -d "$CHECKOUT/.git" ]]; then
      die "$CHECKOUT is no longer a git checkout"
    fi

    git_root pull --quiet --ff-only

    status="$(git_root status --porcelain --untracked-files=no)"
    if [[ -n "$status" ]]; then
      die "the checkout has uncommitted changes; commit or restore them first"
    fi

    current="$(git_root rev-parse HEAD)"
    upstream="$(git_root rev-parse "origin/$BRANCH")"
    if [[ "$current" != "$upstream" ]]; then
      die "the checkout is not at origin/$BRANCH; refusing to run the installer"
    fi

    # Re-check after the pull: the fetched files must still be root-owned and
    # read-only before the installer runs as root.
    ensure_root_owned_source

    # Pass the layout the install was created with. Without these flags an update
    # reset a custom --dir/--data/--music/--user install to the defaults.
    installer_args=(--update --branch "$BRANCH")
    [[ -n "${APP_DIR:-}" ]] && installer_args+=(--dir "$APP_DIR")
    [[ -n "${DATA_DIR:-}" ]] && installer_args+=(--data "$DATA_DIR")
    [[ -n "${MUSIC_DIR:-}" ]] && installer_args+=(--music "$MUSIC_DIR")
    [[ -n "${SERVICE_USER:-}" ]] && installer_args+=(--user "$SERVICE_USER")
    exec bash "$SOURCE_DIR/scripts/install.sh" "${installer_args[@]}"
    ;;

  *)
    die "usage: $0 git <rev-parse|fetch>... | update"
    ;;
esac
