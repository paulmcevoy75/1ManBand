#!/bin/bash
# Run on a Mac: installer/mac/build.sh <version> <arm64|x64>
# Builds installer/mac/bin/1ManBand-<version>-mac-<chip>.dmg
set -euo pipefail
version="${1:-0.3.0}"
arch="${2:-arm64}"
here="$(cd "$(dirname "$0")" && pwd)"
root="$here/../.."
chip=$([ "$arch" = arm64 ] && echo apple-silicon || echo intel)
work="$here/obj/$arch"
app="$work/dmg/1ManBand.app"

rm -rf "$work"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources" "$here/bin"
dotnet publish "$root/src/OneManBand.Mac/OneManBand.Mac.csproj" -c Release -r "osx-$arch" --self-contained true \
  -p:Version="$version" -p:DebugType=none -o "$app/Contents/MacOS" -v q -nologo
sed "s/VERSION/$version/" "$here/Info.plist" > "$app/Contents/Info.plist"
cp "$root/LICENSE" "$root/THIRD-PARTY-NOTICES.txt" "$app/Contents/Resources/"
# Signed without an Apple developer account, so macOS asks for confirmation the first time.
codesign --force --deep --sign - "$app"
codesign --verify --deep "$app"
ln -s /Applications "$work/dmg/Applications"
dmg="$here/bin/1ManBand-$version-mac-$chip.dmg"
hdiutil create -volname 1ManBand -srcfolder "$work/dmg" -ov -format UDZO "$dmg"
