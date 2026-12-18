#!/usr/bin/env bash
# StickLock per-user installer for Linux. Never needs root.
#
#   ~/.local/opt/StickLock          application files (and this script, for update/status/uninstall)
#   ~/.local/share/applications     launcher entry
#   ~/.sticklock                    your settings (never touched except by `uninstall --purge`)
#
# Usage:
#   ./install.sh [install]            install or upgrade from this extracted tarball
#   ~/.local/opt/StickLock/install.sh update [--pre | --version X.Y.Z] [--yes]
#                                     download the newest release tarball (default: newest stable;
#                                     --pre includes pre-releases), verify it, and install it
#   ~/.local/opt/StickLock/install.sh status [--offline]
#                                     show what is installed and whether a newer release exists
#   ~/.local/opt/StickLock/install.sh uninstall [--purge] [--yes]
#                                     remove the app (--purge also deletes ~/.sticklock)
set -euo pipefail

REPO="zombiehausAI/StickLock"
SRC="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
DATA_HOME="${XDG_DATA_HOME:-$HOME/.local/share}"
DEST="$(realpath -m "$DATA_HOME/../opt/StickLock")"
APPS="$DATA_HOME/applications"
AUTOSTART="${XDG_CONFIG_HOME:-$HOME/.config}/autostart/sticklock.desktop"
SETTINGS="$HOME/.sticklock"

die() { echo "error: $*" >&2; exit 1; }
need() { command -v "$1" >/dev/null 2>&1 || die "'$1' is required for this command."; }

installed_version() { [[ -f "$DEST/VERSION" ]] && tr -d '[:space:]' < "$DEST/VERSION" || true; }

# 0 (true) when $1 is a newer version than $2. Handles 1.2.0 > 1.2.0-beta.3 > 1.2.0-alpha.9.
is_newer() {
    local a="${1#v}" b="${2#v}"
    [[ "$a" == "$b" ]] && return 1
    local abase="${a%%-*}" bbase="${b%%-*}"
    if [[ "$abase" != "$bbase" ]]; then
        [[ "$(printf '%s\n%s\n' "$abase" "$bbase" | sort -V | tail -n1)" == "$abase" ]]
        return
    fi
    [[ "$a" != *-* ]] && return 0      # a is the final release, b is a pre-release
    [[ "$b" != *-* ]] && return 1
    [[ "$(printf '%s\n%s\n' "${a#*-}" "${b#*-}" | sort -V | tail -n1)" == "${a#*-}" ]]
}

# Sets REL_JSON to the newest matching release (stable only, or including pre-releases).
fetch_release() {
    need curl
    local url="https://api.github.com/repos/$REPO/releases/latest"
    [[ "${1:-}" == "pre" ]] && url="https://api.github.com/repos/$REPO/releases?per_page=1"
    [[ "${1:-}" == v:* ]] && url="https://api.github.com/repos/$REPO/releases/tags/v${1#v:}"
    REL_JSON="$(curl -fsSL --max-time 15 -H 'Accept: application/vnd.github+json' "$url")" || return 1
    REL_TAG="$(grep -o '"tag_name": *"[^"]*"' <<<"$REL_JSON" | head -n1 | sed 's/.*: *"\(.*\)"/\1/')"
    REL_TARBALL_URL="$(grep -o '"browser_download_url": *"[^"]*linux-x64\.tar\.gz"' <<<"$REL_JSON" | head -n1 | sed 's/.*: *"\(.*\)"/\1/')"
    REL_SUMS_URL="$(grep -o '"browser_download_url": *"[^"]*checksums\.sha256"' <<<"$REL_JSON" | head -n1 | sed 's/.*: *"\(.*\)"/\1/')"
    [[ -n "$REL_TAG" && -n "$REL_TARBALL_URL" ]]
}

do_install() {
    local wait_pid="" relaunch=0
    while [[ $# -gt 0 ]]; do
        case "$1" in
            --relaunch) relaunch=1 ;;
            --wait-pid) wait_pid="${2:-}"; shift ;;
            *) die "unknown option: $1" ;;
        esac
        shift
    done

    [[ -x "$SRC/StickLock" ]] || die "run this from the extracted StickLock tarball (StickLock binary not found next to install.sh)."
    [[ "$SRC" != "$DEST" ]] || die "already running from the install folder; use 'update' to upgrade."

    if [[ -n "$wait_pid" ]]; then
        for _ in $(seq 1 100); do kill -0 "$wait_pid" 2>/dev/null || break; sleep 0.1; done
    fi

    local old new
    old="$(installed_version)"
    new="$(tr -d '[:space:]' < "$SRC/VERSION" 2>/dev/null || echo unknown)"

    mkdir -p "$(dirname "$DEST")" "$APPS"
    # Stage, then swap, so a failed copy never leaves a half-installed app. ~/.sticklock is never touched.
    local stage="$DEST.new"
    rm -rf "$stage"
    mkdir -p "$stage"
    cp -a "$SRC"/. "$stage"/
    rm -f "$stage/sticklock.desktop"
    chmod +x "$stage/StickLock" "$stage/install.sh"
    rm -rf "$DEST.old"
    [[ -d "$DEST" ]] && mv "$DEST" "$DEST.old"
    mv "$stage" "$DEST"
    rm -rf "$DEST.old"

    sed "s|@INSTALL_DIR@|$DEST|g" "$SRC/sticklock.desktop" > "$APPS/sticklock.desktop"
    command -v update-desktop-database >/dev/null 2>&1 && update-desktop-database "$APPS" >/dev/null 2>&1 || true

    if [[ -z "$old" ]]; then echo "Installed StickLock $new to $DEST"
    elif [[ "$old" == "$new" ]]; then echo "Reinstalled StickLock $new in $DEST"
    else echo "Updated StickLock $old -> $new in $DEST"; fi

    if (( relaunch )); then
        nohup setsid "$DEST/StickLock" >/dev/null 2>&1 &
        command -v notify-send >/dev/null 2>&1 && notify-send -i "$DEST/wwwroot/icon.png" "StickLock updated" "Now running version $new." || true
    else
        echo "Launch 'StickLock' from your application menu, or run: $DEST/StickLock"
        echo "Optional helpers: zenity or kdialog (file pickers), notify-send (notifications),"
        echo "libayatana-appindicator3 (tray icon), and any Chromium-based browser (app window)."
    fi
}

do_update() {
    local pre="" yes=0 relaunch=0 wait_pid=""
    while [[ $# -gt 0 ]]; do
        case "$1" in
            --pre) pre="pre" ;;
            --version) pre="v:${2:-}"; shift ;;
            --yes|-y) yes=1 ;;
            --relaunch) relaunch=1; yes=1 ;;
            --wait-pid) wait_pid="${2:-}"; shift ;;
            *) die "unknown option: $1" ;;
        esac
        shift
    done
    need tar; need sha256sum

    local cur; cur="$(installed_version)"
    [[ -n "$cur" ]] || die "StickLock is not installed (no $DEST/VERSION). Run install.sh from the tarball first."
    fetch_release "$pre" || die "could not find a Linux release on GitHub (offline, rate-limited, or no tarball attached)."
    local latest="${REL_TAG#v}"

    if ! is_newer "$latest" "$cur"; then
        echo "StickLock $cur is up to date (latest: $latest)."
        return 0
    fi
    echo "Update available: $cur -> $latest"
    if (( ! yes )); then
        read -r -p "Install it now? [y/N] " ans
        [[ "$ans" =~ ^[Yy] ]] || { echo "Cancelled."; return 0; }
    fi

    local work; work="$(mktemp -d)"
    trap 'rm -rf "$work"' RETURN
    local file="${REL_TARBALL_URL##*/}"
    echo "Downloading $file ..."
    curl -fL --progress-bar -o "$work/$file" "$REL_TARBALL_URL" || die "download failed."

    if [[ -n "$REL_SUMS_URL" ]] && curl -fsSL -o "$work/checksums.sha256" "$REL_SUMS_URL"; then
        (cd "$work" && grep " \**$file\$" checksums.sha256 | sha256sum -c --quiet -) \
            || die "checksum mismatch for $file; aborting."
        echo "Checksum OK."
    else
        die "no checksums.sha256 published for this release; refusing to install an unverified download."
    fi

    tar -C "$work" -xzf "$work/$file"
    local args=()
    (( relaunch )) && args+=(--relaunch)
    [[ -n "$wait_pid" ]] && args+=(--wait-pid "$wait_pid")
    "$work/StickLock/install.sh" install "${args[@]}"
}

# Installs from a tarball that was already downloaded and verified (used by the in-app updater).
do_install_tarball() {
    local file="${1:-}"; shift || true
    [[ -f "$file" ]] || die "tarball not found: $file"
    need tar
    local work; work="$(mktemp -d)"
    trap 'rm -rf "$work"' RETURN
    tar -C "$work" -xzf "$file"
    "$work/StickLock/install.sh" install "$@"
}

do_status() {
    local offline=0
    [[ "${1:-}" == "--offline" ]] && offline=1
    local cur; cur="$(installed_version)"
    if [[ -z "$cur" ]]; then
        echo "StickLock is not installed for this user ($DEST)."
        return 1
    fi
    echo "Installed version : $cur"
    echo "Install folder    : $DEST"
    [[ -f "$APPS/sticklock.desktop" ]] && echo "Menu entry        : yes" || echo "Menu entry        : missing (run install.sh from the tarball to repair)"
    [[ -f "$AUTOSTART" ]] && echo "Launch at login   : on" || echo "Launch at login   : off"
    [[ -d "$SETTINGS" ]] && echo "Settings          : $SETTINGS" || echo "Settings          : none yet"
    if pgrep -f "$DEST/StickLock" >/dev/null 2>&1; then echo "Running           : yes"; else echo "Running           : no"; fi

    (( offline )) && return 0
    local pre=""
    [[ "$cur" == *-* ]] && pre="pre"
    if fetch_release "$pre" 2>/dev/null; then
        if is_newer "${REL_TAG#v}" "$cur"; then
            echo "Latest release    : ${REL_TAG#v} (update available: run '$DEST/install.sh update')"
        else
            echo "Latest release    : ${REL_TAG#v} (up to date)"
        fi
    else
        echo "Latest release    : unknown (could not reach GitHub)"
    fi
}

do_uninstall() {
    local purge=0 yes=0
    for a in "$@"; do
        case "$a" in
            --purge) purge=1 ;;
            --yes|-y) yes=1 ;;
            *) die "unknown option: $a" ;;
        esac
    done
    pkill -f "$DEST/StickLock" 2>/dev/null || true
    rm -rf "$DEST" "$DEST.new" "$DEST.old" "$APPS/sticklock.desktop" "$AUTOSTART"
    command -v update-desktop-database >/dev/null 2>&1 && update-desktop-database "$APPS" >/dev/null 2>&1 || true
    echo "StickLock removed."
    if (( purge )); then
        if (( ! yes )); then
            read -r -p "Also delete your settings, mappings and plugins in $SETTINGS? [y/N] " ans
            [[ "$ans" =~ ^[Yy] ]] || { echo "Settings kept in $SETTINGS."; return 0; }
        fi
        rm -rf "$SETTINGS"
        echo "Settings deleted."
    else
        echo "Your settings in $SETTINGS were kept (use --purge to delete them)."
    fi
}

cmd="${1:-install}"
[[ $# -gt 0 ]] && shift
case "$cmd" in
    install)            do_install "$@" ;;
    update)             do_update "$@" ;;
    install-tarball)    do_install_tarball "$@" ;;
    status)             do_status "$@" ;;
    uninstall|--uninstall) do_uninstall "$@" ;;
    -h|--help|help)     sed -n '2,19p' "${BASH_SOURCE[0]}" | sed 's/^# \{0,1\}//' ;;
    *)                  die "unknown command '$cmd' (install | update | status | uninstall)" ;;
esac
