#!/usr/bin/env bash
# Builds artifacts/StickLock-v<version>-linux-x86_64.rpm from the staging folder that build-linux.sh produced.
# Usage: scripts/build-rpm.sh [version]      (run scripts/build-linux.sh first)
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT"

if [[ $# -ge 1 ]]; then
    VERSION="$1"
else
    major=$(grep -oP '"major"\s*:\s*\K\d+' version.json)
    minor=$(grep -oP '"minor"\s*:\s*\K\d+' version.json)
    patch=$(grep -oP '"patch"\s*:\s*\K\d+' version.json)
    VERSION="$major.$minor.$patch"
fi

STAGE="$ROOT/artifacts/staging/StickLock"
if [[ ! -x "$STAGE/StickLock" ]]; then
    echo "Staging folder not found: run scripts/build-linux.sh first." >&2
    exit 1
fi

# RPM versions cannot contain '-'; use '~' so pre-releases sort before the final release (1.1.0~beta.5 < 1.1.0).
RPM_VERSION="${VERSION//-/\~}"

TOP="$ROOT/artifacts/rpmbuild"
rm -rf "$TOP"
mkdir -p "$TOP"/{BUILD,RPMS,SRPMS,SPECS,SOURCES}

rpmbuild -bb installer/linux/sticklock.spec \
    --target x86_64 \
    --define "_topdir $TOP" \
    --define "pkg_version $RPM_VERSION" \
    --define "stage_dir $STAGE" \
    --define "desktop_file $ROOT/installer/linux/sticklock.desktop"

OUT="artifacts/StickLock-v${VERSION}-linux-x86_64.rpm"
cp "$TOP"/RPMS/x86_64/sticklock-*.rpm "$OUT"
rm -rf "$TOP"
echo "Created $OUT"
