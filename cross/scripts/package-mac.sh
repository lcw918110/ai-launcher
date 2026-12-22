#!/bin/zsh
# macOS：从 App 发布目录生成 .app bundle + .dmg（沿用稳定版 sign-app.sh 的 ad-hoc 签名 + quarantine 经验）。
set -eu
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="$ROOT/artifacts"
PUB="$OUT/app-osx-arm64"
APP="$OUT/AI启动器-cross.app"
DMG="$OUT/ai-launcher-cross-macos.dmg"
[[ -d "$PUB" ]] || { echo "先跑 build-all.sh" >&2; exit 1; }

rm -rf "$APP"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
cp -R "$PUB/." "$APP/Contents/MacOS/"
cat > "$APP/Contents/Info.plist" <<'PLIST'
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
  <key>CFBundleName</key><string>AI启动器-cross</string>
  <key>CFBundleIdentifier</key><string>com.ai-launcher.cross</string>
  <key>CFBundleExecutable</key><string>AiLauncher.App</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleShortVersionString</key><string>0.6.0</string>
  <key>LSMinimumSystemVersion</key><string>11.0</string>
</dict></plist>
PLIST
chmod +x "$APP/Contents/MacOS/AiLauncher.App"

# ad-hoc 签名（无 Developer ID 时不强求公证；安装脚本会清 quarantine）
if security find-identity -v -p codesigning 2>/dev/null | grep -q .; then
  codesign --force --deep --options runtime --timestamp --sign - "$APP" 2>/dev/null || codesign --force --deep --sign - "$APP"
else
  codesign --force --deep --sign - "$APP" 2>/dev/null || true
fi
codesign --verify --deep --strict "$APP" 2>/dev/null || true

rm -f "$DMG"
hdiutil create -volname "AI启动器-cross" -srcfolder "$APP" -ov -format UDZO "$DMG" >/dev/null
echo "macOS 打包完成：$APP / $DMG"
