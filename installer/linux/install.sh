#!/usr/bin/env bash
# Installs StickLock for the current user (no root needed):
#   ~/.local/opt/StickLock            application files
#   ~/.local/share/applications       launcher entry
# Usage: ./install.sh            install / upgrade
#        ./install.sh --uninstall
set -euo pipefail

SRC="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
DEST="${XDG_DATA_HOME:-$HOME/.local/share}/../opt/StickLock"
DEST="$(realpath -m "$DEST")"
APPS="${XDG_DATA_HOME:-$HOME/.local/share}/applications"
AUTOSTART="${XDG_CONFIG_HOME:-$HOME/.config}/autostart/sticklock.desktop"

if [[ "${1:-}" == "--uninstall" ]]; then
    rm -rf "$DEST" "$APPS/sticklock.desktop" "$AUTOSTART"
    echo "StickLock removed. Your settings in ~/.sticklock were kept."
    exit 0
fi

mkdir -p "$DEST" "$APPS"
# Replace app files but never touch ~/.sticklock (config, mappings, plugins).
rm -rf "$DEST"/*
cp -a "$SRC"/. "$DEST"/
rm -f "$DEST/install.sh" "$DEST/sticklock.desktop"
chmod +x "$DEST/StickLock"
sed "s|@INSTALL_DIR@|$DEST|g" "$SRC/sticklock.desktop" > "$APPS/sticklock.desktop"
command -v update-desktop-database >/dev/null 2>&1 && update-desktop-database "$APPS" || true

echo "Installed to $DEST"
echo "Launch 'StickLock' from your application menu, or run: $DEST/StickLock"
echo
echo "Optional helpers: zenity or kdialog (file pickers), notify-send (notifications),"
echo "libayatana-appindicator3 (tray icon), and any Chromium-based browser (app window)."
