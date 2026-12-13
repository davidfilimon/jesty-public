#!/bin/bash
# Root-owned helper behind the "Server update" card.
#
# install.sh copies this file to /usr/local/libexec/jesty-update (root:root,
# 0755) and writes /usr/local/libexec/jesty-update.conf with the checkout and
# owner it should use. Hand edits to the installed copy are overwritten.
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

# The checkout belongs to the person who installed Jesty, not to the service
# account, so git runs as that user with their HOME and credentials.
git_owner() {
  if ! command -v runuser >/dev/null 2>&1; then
    die "runuser is not installed (util-linux)"
  fi
  runuser -u "$OWNER" -- env HOME="$OWNER_HOME" GIT_TERMINAL_PROMPT=0 "$GIT" \
    -c safe.directory="$CHECKOUT" -c safe.directory="$SOURCE_DIR" \
    -C "$SOURCE_DIR" "$@"
}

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
    git_owner "$@"
    ;;

  update)
    shift
    [[ $# -eq 0 ]] || die "update takes no arguments"

    if [[ ! -d "$CHECKOUT/.git" ]]; then
      die "$CHECKOUT is no longer a git checkout"
    fi

    git_owner pull --quiet --ff-only

    status="$(git_owner status --porcelain --untracked-files=no)"
    if [[ -n "$status" ]]; then
      die "the checkout has uncommitted changes; commit or restore them first"
    fi

    current="$(git_owner rev-parse HEAD)"
    upstream="$(git_owner rev-parse "origin/$BRANCH")"
    if [[ "$current" != "$upstream" ]]; then
      die "the checkout is not at origin/$BRANCH; refusing to run the installer"
    fi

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
