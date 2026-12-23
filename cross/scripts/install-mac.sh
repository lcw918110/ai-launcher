#!/bin/zsh
# 仅替换同标识的 cross 包；不更改配置、日志或 Swift 稳定版。
set -eu
ROOT=${0:A:h:h}
src="$ROOT/artifacts/AI启动器-cross.app"
base="$HOME/Applications"
name="AI启动器-cross.app"
dest="$base/$name"
exe=Contents/MacOS/AiLauncher.App
if [[ $# != 0 ]]; then
  [[ $# == 2 && $1 == --test-root && -d "$2" && -f "$2/.installer-test" && ! -L "$2" && ${2:A} == "$ROOT"/home/Applications && ${ROOT:t} == 'upgrade test '* ]] || exit 2
  base=${2:A}; dest="$base/$name"
fi
check() {
  [[ -d "$1" && ! -L "$1" && -x "$1/$exe" ]] || return 1
  [[ $(/usr/libexec/PlistBuddy -c 'Print :CFBundleIdentifier' "$1/Contents/Info.plist") == com.ai-launcher.cross ]] || return 1
  codesign --verify --deep --strict "$1" || return 1
}
check "$src"
mkdir -p "$base"
[[ ! -L "$dest" ]] || exit 2
lock="$base/.ai-launcher-install.lock"
mkdir "$lock" 2>/dev/null || { print -u2 '安装锁已存在，未覆盖应用'; exit 4; }
release_lock() { [[ ! -d "$lock" ]] || /bin/rmdir "$lock"; }
trap 'release_lock' EXIT
check_idle() {
  [[ ${1:-} == --test-root ]] && return 0
  local active
  active=$(/usr/bin/lsappinfo find 'bundleid=com.ai-launcher.cross') || return 3
  if [[ -n "$active" ]] || pgrep -x 'AiLauncher.App' >/dev/null; then
    print -u2 '请先退出运行中的跨平台版，未更改原安装。'; return 3
  fi
}
check_idle "$@"
if [[ -e "$dest" ]]; then check "$dest"; fi
work=$(mktemp -d "$base/.launcher-update.XXXXXXXX")
ditto "$src" "$work/$name"
check "$work/$name"
"$work/$name/$exe" --smoke
"$work/$name/$exe" --selftest >/dev/null
if [[ -e "$dest" ]]; then
  ditto -c -k --keepParent "$dest" "$work/rollback.zip"
  unzip -tq "$work/rollback.zip"
  print "已验证备份：$work/rollback.zip"
  check_idle "$@"
  mv "$dest" "$work/previous.bundle"
fi
rollback() {
  if [[ -d "$dest" ]]; then mv "$dest" "$work/failed.bundle"; fi
  if [[ -d "$work/previous.bundle" ]]; then mv "$work/previous.bundle" "$dest"; fi
  print -u2 '更新失败，已回退'; exit 1
}
mv "$work/$name" "$dest" || rollback
if [[ ${1:-} == --test-root && ${AI_LAUNCHER_TEST_FAIL_AFTER_SWAP:-0} == 1 ]]; then rollback; fi
check "$dest" || rollback
"$dest/$exe" --smoke || rollback
"$dest/$exe" --selftest >/dev/null || rollback
if [[ -d "$work/previous.bundle" && ${1:-} != --test-root ]]; then /usr/bin/trash "$work/previous.bundle"; fi
release_lock
trap - EXIT
print "已安装：$dest"
