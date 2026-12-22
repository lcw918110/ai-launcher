#!/bin/zsh
# 五 RID 交叉构建：一台机器产出三平台可执行（.NET 自带交叉发布，无 Wine）。
set -eu
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="$ROOT/artifacts"
RIDS=(osx-arm64 osx-x64 linux-x64 win-x64 win-arm64)
mkdir -p "$OUT"
for rid in "${RIDS[@]}"; do
  echo "==> publish $rid"
  dotnet publish "$ROOT/src/AiLauncher.Platform/AiLauncher.Platform.csproj" \
    -c Release -r "$rid" --self-contained true -o "$OUT/$rid" --nologo -v q
  [[ -d "$OUT/$rid" ]] || { echo "发布失败：$rid" >&2; exit 1; }
done
echo "五 RID 构建完成：$OUT"
