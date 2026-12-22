#!/bin/zsh
# 从 Swift Core 导出 Parity 基线 JSON（B1）。只读 src/Core.swift，不改产品代码。
# 用法：./scripts/export-golden.sh [输出路径，默认 cross/golden/core.json]
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="${1:-$ROOT/cross/golden/core.json}"
BUILD="$(mktemp -d /tmp/ai-launcher-golden.XXXXXX)"
trap 'rm -rf "$BUILD"' EXIT

# Swift 多文件编译只允许一个文件含顶层语句，且必须叫 main.swift。
cp "$ROOT/src/Core.swift" "$BUILD/Core.swift"
cp "$ROOT/scripts/export-golden.swift" "$BUILD/main.swift"
swiftc -O "$BUILD/Core.swift" "$BUILD/main.swift" -o "$BUILD/export-golden"

mkdir -p "$(dirname "$OUT")"
"$BUILD/export-golden" "$OUT"
print -r -- "golden 已导出：$OUT"
