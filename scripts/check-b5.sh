#!/bin/zsh
# B5 硬闸：三平台打包脚本存在 + 本机能生成的产物真实可校验 + 安装/卸载/启动说明齐备。
set -u
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
PKG="$ROOT/cross/scripts"
OUT="$ROOT/cross/artifacts"
fail=0
say() { print -r -- "$1"; }
bad() { say "FAIL | $1"; fail=$((fail+1)); }
ok()  { say "PASS | $1"; }

for f in package-mac.sh package-win.ps1 package-linux.sh package-all.sh; do
  [[ -f "$PKG/$f" ]] && ok "打包脚本 $f" || bad "打包脚本 $f"
done

# mac：.app + .dmg（本机真产物）
DMG="$(find "$OUT" -maxdepth 2 -name '*.dmg' 2>/dev/null | head -1)"
if [[ -n "$DMG" ]] && [[ -s "$DMG" ]]; then ok "macOS .dmg 产物存在且非空"
else bad "macOS .dmg 产物存在且非空"; fi
APP="$(find "$OUT" -maxdepth 4 -name '*.app' -type d 2>/dev/null | head -1)"
if [[ -n "$APP" && -f "$APP/Contents/Info.plist" && -d "$APP/Contents/MacOS" ]]; then ok "macOS .app 结构完整（Info.plist + MacOS）"
else bad "macOS .app 结构完整（Info.plist + MacOS）"; fi

# linux：tar.gz（本机可生成）
TGZ="$(find "$OUT" -maxdepth 2 -name '*linux*.tar.gz' 2>/dev/null | head -1)"
if [[ -n "$TGZ" ]] && tar -tzf "$TGZ" >/dev/null 2>&1; then ok "Linux tar.gz 可解包"
else bad "Linux tar.gz 可解包"; fi

# win：MSIX 由 Windows runner 生成；本机只校验脚本具备打包命令与清单
if grep -qE 'makeappx|msix|Msix' "$PKG/package-win.ps1" 2>/dev/null; then ok "Windows MSIX 打包命令存在"
else bad "Windows MSIX 打包命令存在"; fi

# 安装/卸载/启动说明
DOC="$ROOT/cross/docs/打包与安装.md"
if [[ -f "$DOC" ]] && grep -q '卸载' "$DOC" && grep -q '启动' "$DOC" && grep -q '安装' "$DOC"; then ok "三平台安装/卸载/启动说明"
else bad "三平台安装/卸载/启动说明"; fi

say "----"
say "B5: $((fail)) FAIL"
[[ $fail -eq 0 ]]
