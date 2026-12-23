#!/bin/zsh
# macOS：从 App 发布目录生成 .app bundle + .dmg（沿用稳定版 sign-app.sh 的 ad-hoc 签名 + quarantine 经验）。
set -eu
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="$ROOT/artifacts"
if [[ ${1:-} == --isolated ]]; then
  OUT=$(mktemp -d "$ROOT/artifacts/mac-check.XXXXXXXX")
  print "隔离产物：$OUT"
  dotnet publish "$ROOT/src/AiLauncher.App/AiLauncher.App.csproj" -c Release -r osx-arm64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -warnaserror -o "$OUT/app-osx-arm64" --nologo -v q
fi
PUB="$OUT/app-osx-arm64"
APP="$OUT/AI启动器-cross.app"
DMG="$OUT/ai-launcher-cross-macos.dmg"
[[ -d "$PUB" ]] || { echo "先跑 build-all.sh" >&2; exit 1; }

if [[ -d "$APP" ]]; then
  active=$(/usr/bin/lsappinfo find "bundlepath=$APP")
  if [[ -n "$active" ]]; then
    print -u2 '构建目录内的应用正在运行，已阻止覆盖。'; exit 3
  fi
  [[ ! -L "$APP" && -f "$APP/Contents/Info.plist" ]] || exit 2
  mv "$APP" "$(mktemp -d "$OUT/.prior-build.XXXXXXXX")/previous.bundle"
fi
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
# hardened runtime 必须带 JIT entitlements，否则签名后的 CoreCLR 起不来（实测 0x80070008）
ENT="$ROOT/scripts/entitlements.plist"
if security find-identity -v -p codesigning 2>/dev/null | grep -q .; then
  codesign --force --deep --options runtime --entitlements "$ENT" --timestamp --sign - "$APP" 2>/dev/null \
    || codesign --force --deep --entitlements "$ENT" --sign - "$APP"
else
  codesign --force --deep --entitlements "$ENT" --sign - "$APP" 2>/dev/null || true
fi
codesign --verify --deep --strict "$APP"

# 真机闸门：签名后的 app 必须真的能启动并跑过自测 + 原生库加载（静态检查抓不到 JIT/库校验问题）
if "$APP/Contents/MacOS/AiLauncher.App" --selftest >/dev/null 2>&1 \
   && "$APP/Contents/MacOS/AiLauncher.App" --smoke >/dev/null 2>&1; then
  echo "签名后启动自测：PASS（selftest + 原生库 smoke）"
else
  echo "签名后启动自测：FAIL（签名/权限问题，app 起不来）" >&2
  exit 1
fi

# 在登录桌面上运行真实窗口回归，不能用纯 VM 断言代替。
if [[ -z "${CI:-}" && "$(stat -f %Su /dev/console)" == "$(id -un)" ]]; then
  "$APP/Contents/MacOS/AiLauncher.App" --ui-selftest
fi
# 禁止将仅能运行模型自测、不能安全原位升级的版本打进 DMG。
python3 "$ROOT/scripts/check-upgrade.py" "$APP"
rm -f "$DMG"
hdiutil create -volname "AI启动器-cross" -srcfolder "$APP" -ov -format UDZO "$DMG" >/dev/null
echo "macOS 打包完成：$APP / $DMG"
