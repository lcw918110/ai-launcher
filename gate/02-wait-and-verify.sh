#!/bin/zsh
# 无人值守等待 cloud-init 完成，并执行 Linux 闸门（pty 链路）
# 注意：早期版本依赖 xterm/Xvfb；VM 磁盘满导致 apt 安装失败，
# 且实测核心是「脚本在真 TTY 里执行」而非终端品牌，改用 util-linux script。
set -euo pipefail

BASE="$HOME/ai-launcher-gate"
S="$BASE/ssh.sh"

# 等 SSH 可用，而不是等 /tmp/gate-ready：
# cloud-init 的 runcmd 只在实例首次启动跑；复用已初始化镜像时 /tmp 会被清空，
# 标记文件消失但 sshd 已就绪。SSH 可用才是闸门真正的前置条件。
echo "===== 等待 VM SSH 就绪（最多 450 秒）====="
READY=0
for i in $(seq 1 90); do
  if $S "true" 2>/dev/null; then
    echo "SSH 就绪（第 ${i} 次探测）"
    $S "cat /tmp/gate-ready 2>/dev/null || echo '(gate-ready 标记已随重启清空，SSH 已就绪)'"
    READY=1
    break
  fi
  printf "."
  sleep 5
done
echo
[[ "$READY" = "1" ]] || { echo "VM SSH 超时未就绪" >&2; exit 1; }

echo
echo "===== VM 基础信息 ====="
$S "uname -srm; echo '---'; . /etc/os-release && echo \"\$PRETTY_NAME\"; echo '---'; command -v script rsync ssh || true"

echo
exec "$(dirname "$0")/04-linux-gate-repro.sh"
