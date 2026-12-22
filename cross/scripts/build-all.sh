#!/bin/zsh
# 五 RID 交叉构建：一台机器产出三平台可执行（.NET 自带交叉发布，无 Wine）。
# Platform 出全部 5 RID；App（Avalonia）出 3 个主力 RID，其余按需要扩展。
set -eu
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="$ROOT/artifacts"
RIDS=(osx-arm64 osx-x64 linux-x64 win-x64 win-arm64)
APP_RIDS=(osx-arm64 linux-x64 win-x64)
mkdir -p "$OUT"
for rid in "${RIDS[@]}"; do
  echo "==> publish Platform $rid"
  dotnet publish "$ROOT/src/AiLauncher.Platform/AiLauncher.Platform.csproj" \
    -c Release -r "$rid" --self-contained true -o "$OUT/$rid" --nologo -v q
  [[ -d "$OUT/$rid" ]] || { echo "发布失败：$rid" >&2; exit 1; }
done
for rid in "${APP_RIDS[@]}"; do
  echo "==> publish App $rid (-warnaserror)"
  dotnet publish "$ROOT/src/AiLauncher.App/AiLauncher.App.csproj" \
    -c Release -r "$rid" --self-contained true -p:PublishSingleFile=true \
    -p:EnableCompressionInSingleFile=true -warnaserror \
    -o "$OUT/app-$rid" --nologo -v q
  [[ -d "$OUT/app-$rid" ]] || { echo "App 发布失败：$rid" >&2; exit 1; }
done
echo "交叉构建完成：Platform 5 RID + App 3 RID -> $OUT"
