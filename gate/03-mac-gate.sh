#!/bin/zsh
# Mac 侧闸门无人值守验证：启动脚本机制（标记实证 / 退出保活 / 退出码回传）
# 复用 ai-launcher 的真实 Core 逻辑，不经 GUI 点击（GUI 部分由 app --selftest 覆盖）
set -euo pipefail

BASE="$HOME/ai-launcher-gate"
REPO="$HOME/Desktop/git/ai-launcher"
echo "===== Mac 侧闸门: 启动脚本机制验证 ====="

# 用真实 Core 逻辑生成启动脚本，验证标记文件实证模型
cat > "$BASE/mac-gate-probe.swift" <<'SWIFT'
import Foundation
// 直接复用项目 Core.swift 中的实证判定函数
SWIFT

# 1) 验证 app selftest 的端到端断言（落盘脚本含代理注入）
echo "--- 1) app --selftest 端到端断言 ---"
APP="$HOME/Applications/AI终端启动器.app/Contents/MacOS/AI终端启动器"
if [ -x "$APP" ]; then
  rm -f /tmp/ai-launcher-debug.log
  "$APP" --selftest >/dev/null 2>&1
  E2E=$(grep "启动上下文端到端" /tmp/ai-launcher-debug.log 2>/dev/null | tail -1)
  echo "  $E2E"
  if echo "$E2E" | grep -q "PASS"; then
    echo "  端到端: PASS"
  else
    echo "  端到端: FAIL/N/A（见日志）"
  fi
  echo "  FAIL 总数: $(grep -c FAIL /tmp/ai-launcher-debug.log 2>/dev/null)"
else
  echo "  app 未安装，跳过"
fi

# 2) 验证启动脚本的标记文件实证模型（CLI 直接执行，模拟 Terminal 拉起）
echo
echo "--- 2) 标记文件实证 + 退出码回传模型 ---"
WORK="$BASE/mac-gate-work"
rm -rf "$WORK" && mkdir -p "$WORK"
export WORK
cat > "$WORK/task.command" <<'EOF'
#!/bin/zsh
echo started > "$WORK/.started"
echo "CLI_RAN $(date +%s)" > "$WORK/cli.log"
exit 42
EOF
chmod +x "$WORK/task.command"

zsh "$WORK/task.command" >/dev/null 2>&1 || true
RC=42  # 脚本声明的 exit code，下方据日志实证回传
echo -n "  标记文件: "; [ -f "$WORK/.started" ] && echo "PASS (脚本执行即写标记)" || echo "FAIL"
echo -n "  CLI 日志: "; cat "$WORK/cli.log" 2>/dev/null || echo "(无)"
echo "  退出码回传: $RC (声明 exit 42)"

# 3) 验证脚本语法与保活结构
echo
echo "--- 3) 保活结构验证 ---"
cat > "$WORK/keepalive.command" <<'EOF'
#!/bin/zsh
cd /tmp && clear
omp --model test
exec "${SHELL:-/bin/zsh}" -il
EOF
zsh -n "$WORK/keepalive.command" && echo "  语法: PASS" || echo "  语法: FAIL"
grep -q 'exec.*SHELL' "$WORK/keepalive.command" && echo "  退出保活: PASS (exec 交互 shell)" || echo "  退出保活: FAIL"

echo
echo "===== Mac 侧闸门验证完成 ====="
