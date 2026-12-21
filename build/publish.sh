#!/usr/bin/env bash
# Makes a ready-to-run doopGames for one system, with .NET included, so it opens with a double-click:
#
#   ./build/publish.sh win-x64      ->  dist/doopGames-<version>-win-x64/doopGames.exe
#   ./build/publish.sh osx-arm64    ->  dist/doopGames-<version>-osx-arm64/doopGames.app   (Apple silicon)
#   ./build/publish.sh osx-x64      ->  dist/doopGames-<version>-osx-x64/doopGames.app     (Intel Macs)
#   ./build/publish.sh linux-x64    ->  dist/doopGames-<version>-linux-x64/doopGames
#
# Each folder is also zipped. Builds for any system work from any system (needs the .NET SDK).
# Set WITH_WINDOWS_PLAYER=0 to leave out the Windows player that Mac/Linux editors use for Xbox PC builds.
set -euo pipefail

RID="${1:?Usage: build/publish.sh <win-x64|osx-arm64|osx-x64|linux-x64>}"
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"
VERSION="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' Directory.Build.props | head -1)"
NAME="doopGames-${VERSION}-${RID}"
OUT="dist/${NAME}"
rm -rf "$OUT" "dist/${NAME}.zip"

case "$RID" in
  osx-*) APP="$OUT/doopGames.app/Contents/MacOS" ;;
  *)     APP="$OUT" ;;
esac

echo "== Restoring for $RID"
# The editor's publish also publishes the player for this runtime, so restore it for that runtime first.
dotnet restore src/DoopGames.Player/DoopGames.Player.csproj -r "$RID" -p:SelfContained=true

echo "== Publishing the editor for $RID"
# No single-file publish: the script compiler needs the framework assemblies as real files.
dotnet publish src/DoopGames.Editor/DoopGames.Editor.csproj -c Release -r "$RID" --self-contained true \
  -p:DebugType=none -p:GenerateDocumentationFile=false -o "$APP"
# (The editor's PublishPlayer target puts a matching self-contained player in $APP/Player.)

if [[ "$RID" != win-* && "${WITH_WINDOWS_PLAYER:-1}" == "1" ]]; then
  echo "== Adding the Windows player (for Xbox PC builds)"
  dotnet publish src/DoopGames.Player/DoopGames.Player.csproj -c Release -r win-x64 --self-contained true \
    -p:DebugType=none -p:GenerateDocumentationFile=false -o "$APP/Players/win-x64"
fi

echo "== Copying the samples"
mkdir -p "$APP/samples"
cp -R samples/. "$APP/samples/"
find "$APP/samples" -mindepth 2 -maxdepth 2 -type d \( -name Library -o -name Builds -o -name bin -o -name obj \) -exec rm -rf {} +
find "$APP/samples" -name "*.Scripts.csproj" -delete

case "$RID" in
  osx-*)
    echo "== Making doopGames.app"
    cat > "$OUT/doopGames.app/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleName</key><string>doopGames</string>
  <key>CFBundleDisplayName</key><string>doopGames</string>
  <key>CFBundleIdentifier</key><string>net.doopgames.editor</string>
  <key>CFBundleExecutable</key><string>doopGames</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleShortVersionString</key><string>${VERSION}</string>
  <key>CFBundleVersion</key><string>${VERSION}</string>
  <key>LSMinimumSystemVersion</key><string>12.0</string>
  <key>NSHighResolutionCapable</key><true/>
</dict>
</plist>
PLIST
    chmod +x "$APP/doopGames"
    # Apple silicon only runs signed code; an ad-hoc signature is enough to run it locally.
    # (Downloads still need right-click > Open the first time unless the app is signed and notarized.)
    if command -v codesign >/dev/null; then codesign --force --deep --sign - "$OUT/doopGames.app"; fi
    ;;
  linux-*)
    chmod +x "$APP/doopGames"
    ;;
esac

cat > "$OUT/README.txt" <<TXT
doopGames ${VERSION} (${RID})

Start it by double-clicking $(case "$RID" in win-*) echo "doopGames.exe";; osx-*) echo "doopGames.app";; *) echo "doopGames";; esac).
Nothing else needs installing: .NET is included.
The Platformer sample is offered on the welcome screen.
TXT

echo "== Zipping"
( cd dist
  if command -v zip >/dev/null; then zip -qry "${NAME}.zip" "$NAME"
  elif command -v 7z >/dev/null; then 7z a -bd -r "${NAME}.zip" "$NAME" >/dev/null
  else powershell -NoProfile -Command "Compress-Archive -Path '$NAME' -DestinationPath '${NAME}.zip'"; fi )

echo "Done: $OUT and dist/${NAME}.zip"
