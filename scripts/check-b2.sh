#!/bin/zsh
# B2 硬闸：Core 移植完成度 + Parity 逐条对齐 + 无 shell 方言残留。
# 失败即非 0，CI 与本地同一脚本。
set -u
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
CORE="$ROOT/cross/src/AiLauncher.Core"
TESTS="$ROOT/cross/tests/AiLauncher.Parity.Tests"
fail=0
say() { print -r -- "$1"; }
bad() { say "FAIL | $1"; fail=$((fail+1)); }
ok()  { say "PASS | $1"; }

# 1. 工程结构
[[ -f "$CORE/AiLauncher.Core.csproj" ]] && ok "Core 工程存在" || bad "Core 工程存在"
[[ -f "$TESTS/AiLauncher.Parity.Tests.csproj" ]] && ok "Parity 工程存在" || bad "Parity 工程存在"

# 2. Core 方言残留硬查（脚本生成不属于 Core，见 PLAN §2.4）
if [[ -d "$CORE" ]]; then
  HITS="$(grep -rnE 'osascript|#!/bin/zsh|/usr/bin/open|export [A-Za-z_][A-Za-z0-9_]*=|exec "\$\{SHELL|NSHomeDirectory|Cocoa|AppKit' "$CORE" --include='*.cs' || true)"
  if [[ -z "$HITS" ]]; then ok "Core 无 shell 方言/AppKit 残留"
  else bad "Core 无 shell 方言/AppKit 残留"; print -r -- "$HITS"; fi
fi

# 3. Parity 全绿 + Core 边界测试全绿
if [[ -f "$TESTS/AiLauncher.Parity.Tests.csproj" ]]; then
  LOG="$(cd "$ROOT/cross" && dotnet test tests/AiLauncher.Parity.Tests/AiLauncher.Parity.Tests.csproj -v q --nologo 2>&1)"
  RC=$?
  N="$(print -r -- "$LOG" | grep -oE '(通过|Passed): +[0-9]+' | grep -oE '[0-9]+' | tail -1)"
  if [[ $RC -eq 0 && -n "$N" && "$N" -gt 0 ]]; then ok "Parity 逐条对齐（dotnet test，通过 $N 条）"
  else bad "Parity 逐条对齐（dotnet test，通过 ${N:-0} 条）"; print -r -- "$LOG" | tail -25; fi
else
  bad "Parity 逐条对齐（dotnet test）"
fi
if [[ -f "$ROOT/cross/tests/AiLauncher.Core.Tests/AiLauncher.Core.Tests.csproj" ]]; then
  LOG="$(cd "$ROOT/cross" && dotnet test tests/AiLauncher.Core.Tests/AiLauncher.Core.Tests.csproj -v q --nologo 2>&1)"
  RC=$?
  N="$(print -r -- "$LOG" | grep -oE '(通过|Passed): +[0-9]+' | grep -oE '[0-9]+' | tail -1)"
  if [[ $RC -eq 0 && -n "$N" && "$N" -gt 0 ]]; then ok "Core 边界断言（dotnet test，通过 $N 条）"
  else bad "Core 边界断言（dotnet test，通过 ${N:-0} 条）"; print -r -- "$LOG" | tail -25; fi
else
  bad "Core 边界断言（dotnet test）"
fi

say "----"
say "B2: $((fail)) FAIL"
[[ $fail -eq 0 ]]
