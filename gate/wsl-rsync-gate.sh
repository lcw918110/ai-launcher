#!/bin/bash
# WSL rsync gate, runs INSIDE a WSL distro (Ubuntu). ASCII-only source.
# Mirrors the rsync cases used for cwRsync in windows-stage0-gate.ps1:
#   throttle (--bwlimit) / incremental / --partial-dir resume.
# Usage: wsl-rsync-gate.sh <work-dir-inside-wsl>
# Writes a UTF-8 result file to <work-dir>/wsl-rsync-result.txt.

set -u
WORK="${1:?usage: wsl-rsync-gate.sh <work-dir>}"
RESULT="$WORK/wsl-rsync-result.txt"
: > "$RESULT"

log() {
  echo "$1"
  echo "$1" >> "$RESULT"
}

log "=== WSL rsync gate $(date -u +%Y-%m-%dT%H:%M:%SZ) ==="
log "uname: $(uname -srm)"
log "rsync: $(rsync --version | head -1)"

failed=0
SRC="$WORK/src"
DST="$WORK/dst"
rm -rf "$SRC" "$DST"
mkdir -p "$SRC"

for i in 1 2 3; do
  printf 'payload-%s\n' "$i" > "$SRC/f$i.txt"
done
head -c 1048576 /dev/urandom > "$SRC/big.bin"

start=$(date +%s)
rsync -a --bwlimit=512 --partial --partial-dir=.rsync-partial "$SRC/" "$DST/" >/dev/null 2>&1
end=$(date +%s)
if [ -f "$DST/big.bin" ]; then
  log "PASS | rsync --bwlimit first run | elapsed $((end-start))s"
else
  log "FAIL | rsync --bwlimit first run | destination missing"
  failed=$((failed+1))
fi

stats=$(rsync -a --bwlimit=512 --partial --partial-dir=.rsync-partial --stats "$SRC/" "$DST/" 2>&1)
n=$(printf '%s\n' "$stats" | sed -n 's/^Number of regular files transferred: *\([0-9]*\).*/\1/p')
if [ "$n" = "0" ]; then
  log "PASS | rsync incremental | second-run transferred files=$n"
else
  log "FAIL | rsync incremental | second-run transferred files=${n:-?}"
  failed=$((failed+1))
fi

mkdir -p "$DST/.rsync-partial"
head -c 524288 "$SRC/big.bin" > "$DST/.rsync-partial/big.bin"
rm -f "$DST/big.bin"
rsync -a --bwlimit=512 --partial --partial-dir=.rsync-partial "$SRC/" "$DST/" >/dev/null 2>&1
src_hash=$(sha256sum "$SRC/big.bin" | awk '{print $1}')
dst_hash=$(sha256sum "$DST/big.bin" 2>/dev/null | awk '{print $1}')
if [ "$src_hash" = "$dst_hash" ] && [ -n "$dst_hash" ]; then
  log "PASS | rsync --partial-dir resume | sha256 match"
else
  log "FAIL | rsync --partial-dir resume | src=$src_hash dst=${dst_hash:-none}"
  failed=$((failed+1))
fi

# Capability note: native Windows path access from WSL (/mnt/c) is the
# practical adapter shape. Record it so selection can weigh path translation.
log "NOTE | work dir mount | $WORK"
log "NOTE | /mnt mounts | $(ls /mnt 2>/dev/null | tr '\n' ' ')"

if [ "$failed" -gt 0 ]; then
  log "=== RESULT: FAIL ($failed cases) ==="
  exit 1
fi
log "=== RESULT: PASS ==="
exit 0
