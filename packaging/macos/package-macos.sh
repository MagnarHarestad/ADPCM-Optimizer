#!/bin/bash
# Builds "ADPCM Optimizer.app" for one Mac architecture and zips it.
#   packaging/macos/package-macos.sh osx-arm64 2.0
# Runs on macOS (GitHub's macos runners, see .github/workflows/macos-release.yml): it needs sips,
# iconutil, codesign and ditto. Windows and Linux are packaged on Windows by tools/Release.ps1.
#
# Apple Silicon will not run a binary with no signature at all, so the bundle is signed ad hoc.
# Without a Developer ID it is not notarised: the first start needs Open Anyway in Privacy &
# Security (macOS 15), right-click > Open (macOS 14), or the quarantine mark removed - the website
# and the release notes say how.
set -euo pipefail

rid="$1"
version="$2"
root="$(cd "$(dirname "$0")/../.." && pwd)"
out="$root/out/$rid"
app="$out/ADPCM Optimizer.app"
zip="$out/ADPCM-Optimizer-$version-macos-${rid#osx-}.zip"

rm -rf "$out"
dotnet publish "$root/src/AdpcmOptimizer.App" -c Release -r "$rid" --self-contained true \
  -p:UseAppHost=true -p:DebugType=none -p:Version="$version" -o "$out/publish"

mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
cp -R "$out/publish/." "$app/Contents/MacOS/"
cp "$root/LICENSE" "$root/THIRD-PARTY-NOTICES.md" "$app/Contents/Resources/"
sed "s/VERSION/$version/g" "$root/packaging/macos/Info.plist" > "$app/Contents/Info.plist"

# The icon, from the website's logo (the app icon's 256 px frame), at every size macOS asks for.
iconset="$out/ADPCM-Optimizer.iconset"
mkdir -p "$iconset"
for size in 16 32 64 128 256; do
  sips -z $size $size "$root/docs/logo.png" --out "$iconset/icon_${size}x${size}.png" >/dev/null
  double=$((size * 2))
  sips -z $double $double "$root/docs/logo.png" --out "$iconset/icon_${size}x${size}@2x.png" >/dev/null
done
iconutil -c icns "$iconset" -o "$app/Contents/Resources/ADPCM-Optimizer.icns"

codesign --force --deep --sign - "$app"
codesign --verify --verbose=2 "$app"

ditto -c -k --keepParent "$app" "$zip"
echo "$zip"
