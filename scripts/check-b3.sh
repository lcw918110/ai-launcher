#!/bin/zsh
# B3 硬闸：平台层实现完整度 + 脚本方言各自 golden + 平台判断只在装配处 + 五 RID 可构建。
set -u
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
PLAT="$ROOT/cross/src/AiLauncher.Platform"
TESTS="$ROOT/cross/tests/AiLauncher.Platform.Tests"
fail=0
say() { print -r -- "$1"; }
bad() { say "FAIL | $1"; fail=$((fail+1)); }
ok()  { say "PASS | $1"; }

[[ -f "$PLAT/AiLauncher.Platform.csproj" ]] && ok "Platform 工程存在" || bad "Platform 工程存在"
[[ -f "$TESTS/AiLauncher.Platform.Tests.csproj" ]] && ok "Platform 测试工程存在" || bad "Platform 测试工程存在"
[[ -f "$ROOT/cross/scripts/build-all.sh" ]] && ok "五 RID 构建脚本存在" || bad "五 RID 构建脚本存在"

if [[ -d "$PLAT" ]]; then
  # 平台判断只允许在 DI 装配文件（Registration.cs），散落即红
  HITS="$(grep -rln 'IsOSPlatform\|RuntimeInformation' "$PLAT" --include='*.cs' | grep -v 'Registration.cs' || true)"
  [[ -z "$HITS" ]] && ok "平台判断仅在 Registration.cs" || { bad "平台判断仅在 Registration.cs"; print -r -- "$HITS"; }
  # 脚本方言只在 Platform，不回流 Core（B2 已查 Core，这里查 Platform 确有两套实现）
  grep -rq 'class PowerShellScriptBuilder' "$PLAT" --include='*.cs' && ok "PowerShellScriptBuilder 存在" || bad "PowerShellScriptBuilder 存在"
  grep -rq 'class PosixScriptBuilder' "$PLAT" --include='*.cs' && ok "PosixScriptBuilder 存在" || bad "PosixScriptBuilder 存在"
fi

if [[ -f "$TESTS/AiLauncher.Platform.Tests.csproj" ]]; then
  LOG="$(cd "$ROOT/cross" && dotnet test tests/AiLauncher.Platform.Tests/AiLauncher.Platform.Tests.csproj -v q --nologo 2>&1)"
  RC=$?
  N="$(print -r -- "$LOG" | grep -oE '(通过|Passed): +[0-9]+' | grep -oE '[0-9]+' | tail -1)"
  if [[ $RC -eq 0 && -n "$N" && "$N" -gt 0 ]]; then ok "平台层断言（dotnet test，通过 $N 条）"
  else bad "平台层断言（dotnet test，通过 ${N:-0} 条）"; print -r -- "$LOG" | tail -30; fi
fi

# 五 RID 交叉构建：一台机器产出三平台可执行
if [[ -f "$ROOT/cross/scripts/build-all.sh" ]] && [[ "${B3_SKIP_BUILD:-0}" != "1" ]]; then
  LOG="$("$ROOT/cross/scripts/build-all.sh" 2>&1)"
  if [[ $? -eq 0 ]]; then ok "五 RID 交叉构建"
  else bad "五 RID 交叉构建"; print -r -- "$LOG" | tail -20; fi
fi

say "----"
say "B3: $((fail)) FAIL"
[[ $fail -eq 0 ]]
