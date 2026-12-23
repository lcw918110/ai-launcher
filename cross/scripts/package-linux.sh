#!/bin/sh
# Linux：tar.gz（一台 Mac 即可产出，无需 dpkg-deb；.deb 可后续在 Linux CI 补）。
set -eu
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="$ROOT/artifacts"
PUB="$OUT/app-linux-x64"
STAGE="$OUT/linux-stage/ai-launcher-cross"
[ -d "$PUB" ] || { echo "先跑 build-all.sh" >&2; exit 1; }

rm -rf "$OUT/linux-stage"
mkdir -p "$STAGE"
cp -R "$PUB/." "$STAGE/"
cat > "$STAGE/install.sh" <<'SH'
#!/bin/sh
set -eu
SRC=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd -P)
DEST="${1:-$HOME/.local/ai-launcher-cross}"
case "$DEST" in /*/ai-launcher-cross) ;; *) exit 2 ;; esac
[ ! -L "$DEST" ] || exit 2
mkdir -p "$(dirname "$DEST")"
[ "$SRC" != "$(cd "$(dirname "$DEST")" && pwd -P)/ai-launcher-cross" ] || exit 2
if [ -e "$DEST" ]; then
  [ -f "$DEST/AiLauncher.App" ] && [ -f "$DEST/install.sh" ] || exit 2
fi
work=$(mktemp -d "$(dirname "$DEST")/.launcher-update.XXXXXXXX")
cp -Rp "$SRC" "$work/new"
test -x "$work/new/AiLauncher.App"
if [ -d "$DEST" ]; then
  tar -czf "$work/rollback.tar.gz" -C "$DEST" .
  tar -tzf "$work/rollback.tar.gz" >/dev/null
  mv "$DEST" "$work/previous"
fi
if ! mv "$work/new" "$DEST"; then
  if [ -d "$work/previous" ]; then mv "$work/previous" "$DEST"; fi
  exit 1
fi
printf '已安装到 %s\n' "$DEST"
printf '启动：%s/AiLauncher.App\n' "$DEST"
SH
cat > "$STAGE/uninstall.sh" <<'SH'
#!/bin/sh
set -eu
DEST="${1:-$HOME/.local/ai-launcher-cross}"
case "$DEST" in /*/ai-launcher-cross) ;; *) exit 2 ;; esac
[ ! -L "$DEST" ] && [ -f "$DEST/AiLauncher.App" ] && [ -f "$DEST/install.sh" ] || exit 2
gio trash "$DEST"
printf '已卸载 %s\n' "$DEST"
SH
chmod +x "$STAGE/install.sh" "$STAGE/uninstall.sh" "$STAGE/AiLauncher.App"

TGZ="$OUT/ai-launcher-cross-linux-x64.tar.gz"
rm -f "$TGZ"
tar -czf "$TGZ" -C "$OUT/linux-stage" ai-launcher-cross
echo "Linux 打包完成：$TGZ"
