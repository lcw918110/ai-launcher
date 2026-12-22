#!/bin/zsh
# 无人值守启动 Linux 闸门验证 VM（qemu，headless）
# 默认 TCG：agent 沙箱内 HVF 报 HV_NO_DEVICE，已实测不可用。
# 如需在有 HVF 的机器上跑：QEMU_ACCEL=hvf QEMU_CPU=host ./01-boot-vm.sh
set -euo pipefail

BASE="$HOME/ai-launcher-gate"
IMG="${VM_IMAGE:-$BASE/images/noble-arm64.qcow2}"
SEED="${VM_SEED:-$BASE/images/seed-clean.iso}"
# || true：command -v 失败时别让 set -e 静默退出，交给下面的预检打印指引
QEMU="$(command -v qemu-system-aarch64 || true)"
# -print -quit：避免 pipefail 下 find | head 触发 SIGPIPE 让脚本静默退出
FW="$(find /opt/homebrew /usr/local -name 'edk2-aarch64-code.fd' -print -quit 2>/dev/null)"
PIDFILE="$BASE/vm.pid"
LOG="$BASE/vm-serial.log"
ACCEL="${QEMU_ACCEL:-tcg}"
CPU="${QEMU_CPU:-cortex-a72}"

[[ -n "$QEMU" && -x "$QEMU" ]] || {
  echo "qemu-system-aarch64 未找到。在本地普通终端执行: brew install qemu" >&2
  echo "（agent 沙箱内 brew install 会因 sandbox-exec 失败，需用户本地装）" >&2
  exit 1
}
[[ -f "$IMG" ]] || { echo "镜像不存在: $IMG" >&2; exit 1; }
[[ -f "$SEED" ]] || { echo "seed.iso 不存在: $SEED" >&2; exit 1; }
[[ -n "$FW" ]] || { echo "找不到 edk2-aarch64-code.fd" >&2; exit 1; }

if [[ -f "$PIDFILE" ]] && kill -0 "$(cat "$PIDFILE")" 2>/dev/null; then
  echo "VM 已在运行 (pid $(cat "$PIDFILE"))"
  exit 0
fi

echo "固件: $FW"
echo "镜像: $IMG"
echo "seed: $SEED"
echo "加速: $ACCEL / CPU: $CPU"

"$QEMU" \
  -machine "virt,accel=$ACCEL" \
  -cpu "$CPU" \
  -m 2048 \
  -smp 2 \
  -bios "$FW" \
  -drive "if=none,file=$IMG,format=qcow2,id=hd0" \
  -device virtio-blk-pci,drive=hd0 \
  -cdrom "$SEED" \
  -netdev user,id=n1,hostfwd=tcp::2222-:22 \
  -device virtio-net-pci,netdev=n1 \
  -display none \
  -serial "file:$LOG" \
  -daemonize \
  -pidfile "$PIDFILE" \
  >"$BASE/vm-qemu.out" 2>&1

echo "VM 已启动 (pid $(cat "$PIDFILE"))，串口日志: $LOG"
