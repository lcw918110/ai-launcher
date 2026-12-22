#!/bin/zsh
# B1 基线批验收（TDD 红灯先行）：golden JSON 基线 + 操作契约清单。
# 只读检查，不改任何文件。green 条件：golden 覆盖全部必须类别且每类达最少用例数；
# 契约清单含全部必须章节且条目与 GUI 自测有一一对应标注。
set -uo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
GOLDEN="$ROOT/cross/golden/core.json"
CONTRACT="$ROOT/cross/docs/操作契约清单.md"

pass=0
fail=0
ok()   { print -r -- "  ✓ $1"; pass=$((pass+1)); }
bad()  { print -r -- "  ✗ $1"; fail=$((fail+1)); }

print -r -- "===== B1 基线验收 ====="

# ---- 1. golden JSON ----
if [[ ! -f "$GOLDEN" ]]; then
  bad "golden 不存在: cross/golden/core.json（B1 应产出）"
else
  ok "golden 文件存在"
  python3 - "$GOLDEN" <<'PY'
import json, sys, collections
p = sys.argv[1]
try:
    d = json.load(open(p, encoding="utf-8"))
except Exception as e:
    print("  ✗ golden JSON 解析失败: %s" % e); sys.exit(1)

errs = []
def check(cond, label):
    print(("  ✓ " if cond else "  ✗ ") + label)
    if not cond: errs.append(label)

check(d.get("schema") == 1, "golden schema=1")
check(d.get("source", "").endswith("src/Core.swift"), "golden 标注来源 src/Core.swift")
check(d.get("source_version") == "0.5.9", "golden 标注稳定版 0.5.9")

cases = d.get("cases", [])
check(isinstance(cases, list) and len(cases) > 0, "golden cases 非空")
ids = [c.get("id") for c in cases]
check(len(ids) == len(set(ids)), "golden case id 唯一")

# 每条用例必须字段齐全、输出可比对
bad_cases = [c.get("id") for c in cases
             if not all(k in c for k in ("id", "fn", "category", "input", "output"))]
check(not bad_cases, "每条用例含 id/fn/category/input/output（缺失: %s）" % bad_cases[:5])

# 必须覆盖的类别 + 每类最少用例数
required = {
    "parse": 4,          # 连接串解析/脱敏
    "fill": 3,           # 解析回填规则
    "direction": 3,      # 方向推导/直连判定/浏览前置
    "rsync_args": 4,     # rsync 参数拼装/限速
    "launch_verdict": 3, # 启动实证判定
    "path": 3,           # 路径拆分/拼接
    "format": 3,         # 文案/大小/哈希
    "rsync_flavor": 2,   # 版本解析
    "log_parse": 2,      # 日志结果解析
    "logging": 2,        # 日志轮转判定
    "probe_command": 2,  # 探测命令拼装
    "script_dialect": 3, # macOS zsh 方言基线（标注 platform_specific，不进通用 Parity）
}
by_cat = collections.Counter(c.get("category") for c in cases)
for cat, need in required.items():
    check(by_cat.get(cat, 0) >= need,
          "类别 %-16s 用例 %d >= %d" % (cat, by_cat.get(cat, 0), need))

# platform_specific 用例必须显式标注，避免被误当平台中性进 Parity
unmarked = [c.get("id") for c in cases
            if c.get("category") == "script_dialect" and c.get("platform_specific") is not True]
check(not unmarked, "script_dialect 用例均标注 platform_specific=true（漏标: %s）" % unmarked[:5])

sys.exit(1 if errs else 0)
PY
  [[ $? -eq 0 ]] && pass=$((pass+1)) || fail=$((fail+1))
fi

# ---- 2. 操作契约清单 ----
if [[ ! -f "$CONTRACT" ]]; then
  bad "操作契约清单不存在: cross/docs/操作契约清单.md（B1 应产出）"
else
  ok "操作契约清单文件存在"
  python3 - "$CONTRACT" <<'PY'
import sys, re
text = open(sys.argv[1], encoding="utf-8").read()
errs = []
def check(cond, label):
    print(("  ✓ " if cond else "  ✗ ") + label)
    if not cond: errs.append(label)

# 6 类必须章节
for sec in ("菜单项", "表单字段", "默认值", "提示文案", "操作流程", "快捷键"):
    check(sec in text, "契约含章节: %s" % sec)

# 每条契约要有 GUI 自测对应标注（§4.1：清单条目与 GUI 自测用例一一对应）
matches = re.findall(r"^\|\s*(C\d+|M\d+|K\d+)\s*\|", text, re.M)
check(len(matches) >= 12, "契约条目编号 >= 12（当前 %d）" % len(matches))
check("自测" in text and "对应" in text, "契约含 GUI 自测对应说明")

sys.exit(1 if errs else 0)
PY
  [[ $? -eq 0 ]] && pass=$((pass+1)) || fail=$((fail+1))
fi

print -r -- ""
print -r -- "===== B1 验收: $pass PASS / $fail FAIL ====="
[[ $fail -eq 0 ]]
