#!/bin/zsh
# B4 硬闸：操作契约 28 条逐项落地 + 按钮 Command 接线 + 自测入口 + 全量测试。
set -u
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
APP="$ROOT/cross/src/AiLauncher.App"
CONTRACT="$ROOT/cross/docs/操作契约清单.md"
fail=0
say() { print -r -- "$1"; }
bad() { say "FAIL | $1"; fail=$((fail+1)); }
ok()  { say "PASS | $1"; }

[[ -f "$APP/AiLauncher.App.csproj" ]] && ok "App 工程存在" || bad "App 工程存在"

if [[ -d "$APP" && -f "$CONTRACT" ]]; then
  # 契约编号（M/K/C/D/T/F）必须在 App 源码中有对应实现痕迹（命名约定：FCxx / CmdKxx 等，或编号注释）
  # 只取 6 张表格首列的编号（| M01 | 形态），排除映射表里作为引用出现的编号
  IDS="$(grep -E '^\| [MKCDTF][0-9]{2} \|' "$CONTRACT" | grep -oE '[MKCDTF][0-9]{2}' | sort -u)"
  COUNT="$(print -r -- "$IDS" | grep -c .)"
  [[ "$COUNT" -ge 50 ]] && ok "契约条目编号 $COUNT 条" || bad "契约条目编号 $COUNT 条"
  MISSING=""
  for id in ${(f)IDS}; do
    if ! grep -rq "$id" "$APP" --include='*.cs' --include='*.axaml'; then
      MISSING="$MISSING $id"
    fi
  done
  if [[ -z "$MISSING" ]]; then ok "契约编号全部有 App 实现痕迹"
  else bad "契约编号缺实现:$MISSING"; fi

  # 自测真跑（不只编译）：app --selftest 必须 0 FAIL
  STLOG="$(cd "$ROOT/cross" && dotnet run --project src/AiLauncher.App/AiLauncher.App.csproj -- --selftest 2>&1)"
  if [[ $? -eq 0 && "$STLOG" == *'自测: 0 FAIL'* && "$STLOG" == *'PASS |'* ]]; then ok "模型回归（app --selftest，非窗口验收）"
  else bad "模型回归"; print -r -- "$STLOG" | tail -20; fi
  PROBE="$(cd "$ROOT/cross" && dotnet run --no-build --project src/AiLauncher.App/AiLauncher.App.csproj -- --selftest --instance-probe 2>&1)"
  if [[ $? -eq 0 && "$PROBE" == *'INSTANCE PASS'* ]]; then ok "双进程互斥及退出后重开"
  else bad "单实例回归"; print -r -- "$PROBE" | tail -10; fi

  # 接线：每个 Button 的 Command 绑定必须在 ViewModel 有对应 ICommand 属性
  BUTTONS="$(grep -rhoE 'Command="\{Binding [A-Za-z0-9_]+\}"' "$APP" --include='*.axaml' | sed -E 's/.*Binding ([A-Za-z0-9_]+).*/\1/' | sort -u)"
  UNWIRED=""
  for cmd in ${(f)BUTTONS}; do
    if ! grep -rqE "(ICommand|Command)[^;]*\b$cmd\b|public .*\b$cmd\b.*(Command|RelayCommand)" "$APP" --include='*.cs'; then
      UNWIRED="$UNWIRED $cmd"
    fi
  done
  if [[ -z "$UNWIRED" ]]; then ok "按钮 Command 全部接线到 ViewModel"
  else bad "按钮 Command 未接线:$UNWIRED"; fi

  grep -rq 'selftest\|SelfTest' "$APP" --include='*.cs' && ok "自测入口存在" || bad "自测入口存在"
fi

# 全量 dotnet 测试：必须真实跑出通过条数（没有测试 SDK 时 dotnet test 会静默返回 0，绝不能只信退出码）
LOG="$(cd "$ROOT/cross" && dotnet test tests/AiLauncher.Core.Tests/AiLauncher.Core.Tests.csproj -v q --nologo 2>&1 && dotnet test tests/AiLauncher.Parity.Tests/AiLauncher.Parity.Tests.csproj -v q --nologo 2>&1 && dotnet test tests/AiLauncher.Platform.Tests/AiLauncher.Platform.Tests.csproj -v q --nologo 2>&1)"
RC=$?
COUNTS="$(print -r -- "$LOG" | grep -oE '(通过|Passed): +[0-9]+' | grep -oE '[0-9]+')"
TOTAL="$(print -r -- "$COUNTS" | awk '{s+=$1} END {print s+0}')"
SUITES="$(print -r -- "$COUNTS" | awk '$1>0 {n++} END {print n+0}')"
if [[ $RC -eq 0 && "$SUITES" -eq 3 && "$TOTAL" -ge 80 ]]; then ok "全量 dotnet 测试（3 套，共通过 $TOTAL 条）"
else bad "全量 dotnet 测试（通过 ${TOTAL:-0} 条）"; print -r -- "$LOG" | tail -20; fi

say "----"
say "B4: $((fail)) FAIL"
[[ $fail -eq 0 ]]
