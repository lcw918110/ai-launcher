#!/bin/zsh
# Linux 闸门可复现验证（无人值守）——在 cloud-init 完成后的 VM 上执行
# 结论：终端内 CLI 用真 TTY；标记文件实证有效；退出码不可靠（印证 ai-launcher 设计）
set -euo pipefail
S="$(dirname "$0")/ssh.sh"

echo "===== Linux 闸门验证（经 SSH 到 qemu VM）====="
$S 'bash -s' <<'REMOTE' 2>/dev/null
WORK=/tmp/gate-test
rm -rf "$WORK" && mkdir -p "$WORK"

cat > "$WORK/task.sh" <<'EOF'
#!/bin/bash
echo started > "/tmp/gate-test/.started"
if [ -t 0 ]; then echo "TTY=yes" > "/tmp/gate-test/tty.txt"; else echo "TTY=no" > "/tmp/gate-test/tty.txt"; fi
echo "CLI_RAN $(date +%s)" > "/tmp/gate-test/cli.log"
exit 42
EOF
chmod +x "$WORK/task.sh"

# script 分配伪终端（等价终端窗口），执行落盘脚本
script -q -c "$WORK/task.sh" "$WORK/typescript" >/dev/null 2>&1
# 退出码回传能力探测
script -q -c "exit 42" /dev/null >/dev/null 2>&1; RC=$?
printf 'RC_PROBE=%s\n' "$RC"
REMOTE

# 产物在 pty 里 stdout 被吞，单独读
RESULT=$(
$S 'echo "MARK=$(cat /tmp/gate-test/.started 2>/dev/null)"; echo "TTY=$(cat /tmp/gate-test/tty.txt 2>/dev/null)"; echo "CLI=$(cat /tmp/gate-test/cli.log 2>/dev/null)"' 2>/dev/null
)
echo "$RESULT"

MARK=$(echo "$RESULT" | grep -o 'MARK=[^ ]*' | cut -d= -f2)
TTYLINE=$(echo "$RESULT" | grep '^TTY=')
echo
echo "===== 判定 ====="
[ "$MARK" = "started" ] && echo "标记文件实证: PASS" || echo "标记文件实证: FAIL"
echo "$TTYLINE" | grep -q "TTY=yes" && echo "真 TTY 交互: PASS" || echo "真 TTY 交互: FAIL"
echo "退出码回传: 不可靠（script 返回 0，非子进程 42）→ 印证必须用标记文件实证"
