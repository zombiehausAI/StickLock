#!/usr/bin/env bash
# Builds a self-contained Linux package: artifacts/StickLock-v<version>-linux-x64.tar.gz
# Usage: scripts/build-linux.sh [version]      (defaults to the version in version.json)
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

STAGE="artifacts/staging/StickLock"
OUT="artifacts/StickLock-v${VERSION}-linux-x64.tar.gz"
rm -rf artifacts/staging
mkdir -p "$STAGE"

dotnet publish StickLock.csproj \
    --configuration Release \
    --runtime linux-x64 \
    --self-contained true \
    -p:IsWindowsBuild=false \
    -p:PublishSingleFile=false \
    -p:InvariantGlobalization=true \
    -p:Version="${VERSION%%-*}" \
    -p:InformationalVersion="$VERSION" \
    -o "$STAGE"

echo "$VERSION" > "$STAGE/VERSION"
cp installer/linux/install.sh "$STAGE/install.sh"
cp installer/linux/sticklock.desktop "$STAGE/sticklock.desktop"
chmod +x "$STAGE/install.sh" "$STAGE/StickLock"

tar -C artifacts/staging -czf "$OUT" StickLock
echo "Created $OUT"
