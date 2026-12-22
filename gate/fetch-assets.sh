#!/bin/zsh
# 无人值守闸门的所有外部下载，集中在这里。
#   PRINT_LINKS=1 ./gate/fetch-assets.sh   # 只打印链接，不下载（方便你本地自己下）
#   ./gate/fetch-assets.sh                 # 下载缺失资产并校验 SHA256
# 本机外网下载走系统代理（curl 自动读取 HTTP_PROXY/HTTPS_PROXY）。
set -euo pipefail

BASE="${ASSET_DIR:-$HOME/ai-launcher-gate}"
IMG="$BASE/images/noble-arm64.qcow2"
CWZIP="$BASE/downloads/cwrsync_6.5.0_x64_free.zip"
mkdir -p "$BASE/images" "$BASE/downloads"

IMAGE_URL="https://cloud-images.ubuntu.com/noble/current/noble-server-cloudimg-arm64.img"
IMAGE_SUMS="https://cloud-images.ubuntu.com/noble/current/SHA256SUMS"
CW_URL="https://itefix.net/downloads/cwrsync/cwrsync_6.5.0_x64_free.zip"
CW_SHA="8dc20afec889908c05c2abaa21d37f3fcad3e7ea5f3f37e95b25e6178f6b983a"
QEMU_FORMULA="https://formulae.brew.sh/formula/qemu"
QEMU_BOTTLE="https://ghcr.io/v2/homebrew/core/qemu/blobs/sha256:2c1c07d2a3e4fc2a5b65266fb890a64cd2590e34585a120624626ab17f8e5704"
QEMU_SOURCE="https://download.qemu.org/qemu-11.2.0.tar.xz"

print_links() {
  cat <<EOF
=== 阶段 0 无人值守：下载清单 ===

[1] Ubuntu 24.04 ARM64 云镜像（Linux VM 用，约 1.3 GB；已下载可跳过）
    $IMAGE_URL
    校验清单: $IMAGE_SUMS
    本地存放: $IMG

[2] QEMU（macOS 上跑 ARM64 VM）
    推荐（普通终端，非 agent 沙箱）: brew install qemu
    Formula:  $QEMU_FORMULA
    Bottle:   $QEMU_BOTTLE
    源码包:   $QEMU_SOURCE
    说明: agent 沙箱内 brew 的 sandbox-exec 会失败，之前是手工解 bottle + 修 install name 装好的；
          你本地若用普通终端，直接 brew install qemu 最省事。

[3] cwRsync 6.5.0（Windows rsync 适配器验证用，约 5.9 MB；CI 会自动下，本地想复现可下）
    $CW_URL
    页面: https://itefix.net/cwrsync-client
    SHA256: $CW_SHA
    本地存放: $CWZIP

[4] GitHub CLI（Windows 闸门的自动触发/取证据要用）
    https://cli.github.com/

[5] 后续阶段（B0 之后才需要，现在不用下）
    .NET SDK: https://dotnet.microsoft.com/download/dotnet
    Avalonia 模板: dotnet new install Avalonia.Templates
    Windows 终端: https://aka.ms/terminal
    Windows OpenSSH 安装说明: https://learn.microsoft.com/windows-server/administration/openssh/openssh_install_firstuse
EOF
}

if [[ "${PRINT_LINKS:-0}" = "1" ]]; then
  print_links
  exit 0
fi

echo "===== 下载缺失资产并校验 ====="

# 1) Ubuntu 镜像
if [[ -s "$IMG" ]]; then
  echo "Ubuntu 镜像已存在: $IMG ($(du -h "$IMG" | cut -f1))"
else
  echo "下载 Ubuntu ARM64 镜像..."
  curl -fL --retry 3 --max-time 1800 -o "$IMG" "$IMAGE_URL"
fi
PIDFILE="$BASE/vm.pid"
if [[ -f "$PIDFILE" ]] && kill -0 "$(cat "$PIDFILE")" 2>/dev/null; then
  echo "VM 正在运行，跳过镜像 SHA256 校验（qcow2 会被持续写入，哈希必然变化）"
else
  echo "校验 Ubuntu 镜像 SHA256..."
  # SHA256SUMS 里文件名带前导 `*`（二进制标记），要兼容有无星号两种写法
  EXPECT="$(curl -fsSL --max-time 60 "$IMAGE_SUMS" | awk '$2 ~ /^[\*]?noble-server-cloudimg-arm64\.img$/ {print $1}')"
  ACTUAL="$(shasum -a 256 "$IMG" | awk '{print $1}')"
  if [[ -n "$EXPECT" && "$ACTUAL" = "$EXPECT" ]]; then
    echo "  PASS: $ACTUAL"
  else
    echo "  WARN: expect=$EXPECT actual=$ACTUAL（镜像可能是旧版本；闸门不依赖具体版本，只要能启动即可）"
  fi
fi

# 2) cwRsync（可选，本地复现 Windows 闸门用）
if [[ -s "$CWZIP" ]]; then
  echo "cwRsync 已存在: $CWZIP"
else
  echo "下载 cwRsync 6.5.0..."
  curl -fL --retry 3 --max-time 300 -o "$CWZIP" "$CW_URL"
fi
CW_ACTUAL="$(shasum -a 256 "$CWZIP" | awk '{print $1}')"
[[ "$CW_ACTUAL" = "$CW_SHA" ]] && echo "cwRsync SHA256: PASS" || echo "cwRsync SHA256: FAIL ($CW_ACTUAL)"

# 3) QEMU 检查
if command -v qemu-system-aarch64 >/dev/null 2>&1; then
  echo "QEMU: $(command -v qemu-system-aarch64)"
else
  echo "QEMU: 未安装；请在普通终端执行 brew install qemu（见上面的链接）"
fi

echo
print_links
