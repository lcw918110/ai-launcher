#!/bin/zsh
# 无人值守 SSH 到闸门 VM（不走系统代理）
KEY="$HOME/ai-launcher-gate/seed/id_ed25519"
exec ssh -i "$KEY" \
  -o StrictHostKeyChecking=no \
  -o UserKnownHostsFile=/dev/null \
  -o ConnectTimeout=8 \
  -o LogLevel=ERROR \
  -p 2222 ubuntu@127.0.0.1 "$@"
