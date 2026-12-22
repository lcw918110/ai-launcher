#!/bin/zsh
# 一键三平台打包：mac .app/.dmg + linux tar.gz 本机做；win MSIX 交给 CI（需 Windows SDK）。
set -eu
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
REPO="$(cd "$ROOT/.." && pwd)"
echo "==> build 5 RID + App 3 RID"
"$ROOT/scripts/build-all.sh"
echo "==> package macOS (.app + .dmg)"
"$ROOT/scripts/package-mac.sh"
echo "==> package Linux (tar.gz)"
"$ROOT/scripts/package-linux.sh"
echo "Windows MSIX 请在 windows-latest CI 跑：cross/scripts/package-win.ps1"
echo "产物目录：$ROOT/artifacts"
