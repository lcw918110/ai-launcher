#!/bin/zsh
# 阶段 0 三平台闸门：一键、无人值守、证据落盘。
# Mac 本机 / Linux qemu VM / Windows GitHub Actions runner。
# 外网下载走系统代理（curl / gh 自动读取 HTTP_PROXY、HTTPS_PROXY）。
set -euo pipefail

GATE_DIR="$(cd "$(dirname "$0")" && pwd)"
REPO="$(cd "$GATE_DIR/.." && pwd)"
BASE="$HOME/ai-launcher-gate"
mkdir -p "$BASE/images"

IMG="$BASE/images/noble-arm64.qcow2"
SEED="$BASE/images/seed-clean.iso"
SUMMARY="$BASE/stage0-summary.txt"
: > "$SUMMARY"

echo "===== 阶段 0 闸门（无人值守）=====" | tee -a "$SUMMARY"

# ---------- 资产准备 ----------
if [[ ! -s "$IMG" ]]; then
  echo "下载 Ubuntu Noble ARM64 云镜像（系统代理）..." | tee -a "$SUMMARY"
  curl -fL --retry 3 --max-time 1800 -o "$IMG" \
    "https://cloud-images.ubuntu.com/noble/current/noble-server-cloudimg-arm64.img"
fi
# 最小 cloud-init seed：不 apt install，避免 TCG 下磁盘满。
# hdiutil 默认拒绝覆盖已有镜像，先删再建（-ov 在部分版本上不稳定）。
rm -f "$SEED"
hdiutil makehybrid -iso -joliet -default-volume-name cidata \
  -o "$SEED" "$GATE_DIR/seed-clean" >/dev/null 2>&1

# ---------- Mac ----------
echo | tee -a "$SUMMARY"
echo "===== macOS 闸门 =====" | tee -a "$SUMMARY"
set +e
"$GATE_DIR/03-mac-gate.sh" > "$BASE/mac-gate-result.txt" 2>&1
set -e
cat "$BASE/mac-gate-result.txt" | tee -a "$SUMMARY"
MAC_OK=1
grep -q "端到端: PASS" "$BASE/mac-gate-result.txt" || MAC_OK=0
grep -q "FAIL 总数: 0" "$BASE/mac-gate-result.txt" || MAC_OK=0
grep -q "标记文件: PASS" "$BASE/mac-gate-result.txt" || MAC_OK=0
grep -q "退出保活: PASS" "$BASE/mac-gate-result.txt" || MAC_OK=0

# ---------- Linux ----------
echo | tee -a "$SUMMARY"
echo "===== Linux 闸门 =====" | tee -a "$SUMMARY"
VM_SEED="$SEED" "$GATE_DIR/01-boot-vm.sh" | tee -a "$SUMMARY"
set +e
"$GATE_DIR/02-wait-and-verify.sh" > "$BASE/linux-gate-result.txt" 2>&1
set -e
cat "$BASE/linux-gate-result.txt" | tee -a "$SUMMARY"
LINUX_OK=1
grep -q "标记文件实证: PASS" "$BASE/linux-gate-result.txt" || LINUX_OK=0
grep -q "真 TTY 交互: PASS" "$BASE/linux-gate-result.txt" || LINUX_OK=0

# ---------- Windows（GitHub Actions 真机 runner）----------
echo | tee -a "$SUMMARY"
echo "===== Windows 闸门（CI）=====" | tee -a "$SUMMARY"
BRANCH="$(git -C "$REPO" branch --show-current)"
WF="windows-stage0-gate.yml"
BEFORE="$(gh run list -R lcw918110/ai-launcher -w "$WF" -b "$BRANCH" -L 1 \
  --json databaseId --jq '.[0].databaseId' 2>/dev/null || true)"
gh workflow run "$WF" -R lcw918110/ai-launcher --ref "$BRANCH" >/dev/null 2>&1 || true

RUN_ID=""
for i in $(seq 1 30); do
  CUR="$(gh run list -R lcw918110/ai-launcher -w "$WF" -b "$BRANCH" -L 1 \
    --json databaseId --jq '.[0].databaseId' 2>/dev/null || true)"
  if [[ -n "$CUR" && "$CUR" != "$BEFORE" ]]; then RUN_ID="$CUR"; break; fi
  sleep 2
done
[[ -n "$RUN_ID" ]] || RUN_ID="$BEFORE"

if [[ -n "$RUN_ID" ]]; then
  echo "CI run: https://github.com/lcw918110/ai-launcher/actions/runs/$RUN_ID" | tee -a "$SUMMARY"
  for i in $(seq 1 120); do
    STATE="$(gh run view "$RUN_ID" -R lcw918110/ai-launcher \
      --json status,conclusion --jq '.status + " " + (.conclusion // "")' 2>/dev/null || true)"
    [[ "${STATE%% *}" = "completed" ]] && break
    sleep 5
  done
  echo "CI 状态: $STATE" | tee -a "$SUMMARY"
  # 先清空，避免上次 artifact 残留被误当成这次证据
  rm -rf "$BASE/windows-gate-result"
  gh run download "$RUN_ID" -R lcw918110/ai-launcher \
    -n windows-stage0-gate-result -D "$BASE/windows-gate-result" >/dev/null 2>&1 || true
  if [[ -f "$BASE/windows-gate-result/gate-result.txt" ]]; then
    cat "$BASE/windows-gate-result/gate-result.txt" | tee -a "$SUMMARY"
  fi
  [[ "$STATE" = "completed success" ]] && WIN_OK=1 || WIN_OK=0
else
  echo "未找到 CI run（请确认 workflow 已推送到 $BRANCH）" | tee -a "$SUMMARY"
  WIN_OK=0
fi

# ---------- 汇总 ----------
echo | tee -a "$SUMMARY"
echo "===== 三平台判定 =====" | tee -a "$SUMMARY"
echo "macOS:  $([[ $MAC_OK = 1 ]] && echo PASS || echo FAIL)" | tee -a "$SUMMARY"
echo "Linux:  $([[ $LINUX_OK = 1 ]] && echo PASS || echo FAIL)" | tee -a "$SUMMARY"
echo "Windows:$([[ $WIN_OK = 1 ]] && echo ' PASS' || echo ' FAIL')" | tee -a "$SUMMARY"
echo "证据: $SUMMARY" | tee -a "$SUMMARY"

[[ $MAC_OK = 1 && $LINUX_OK = 1 && $WIN_OK = 1 ]]
