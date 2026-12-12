#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."

if [ -f .env ]; then
  set -a
  # shellcheck disable=SC1091
  source .env
  set +a
fi

mkdir -p data/runtime
PID_FILE="data/runtime/ipv6-bridge.pid"
LOG_FILE="data/runtime/ipv6-bridge.log"

stop_old() {
  if [ -f "$PID_FILE" ]; then
    OLD_PID="$(cat "$PID_FILE" 2>/dev/null || true)"
    if [ -n "$OLD_PID" ] && kill -0 "$OLD_PID" 2>/dev/null; then
      kill "$OLD_PID" 2>/dev/null || true
      sleep 0.3
    fi
    rm -f "$PID_FILE"
  fi
}

if [ "${1:-start}" = "stop" ]; then
  stop_old
  echo "[ipv6-bridge] 已停止。"
  exit 0
fi

if [ -z "${IPV6_BRIDGE_TARGET_HOST:-}" ]; then
  exit 0
fi

stop_old

# 端口已有实例在监听（LaunchAgent com.edualc.ipv6-bridge 常驻托管）时直接复用，避免重复启动因端口冲突而失败
if /usr/sbin/lsof -nP -iTCP:"${IPV6_BRIDGE_PORT:-14380}" -sTCP:LISTEN >/dev/null 2>&1; then
  echo "[ipv6-bridge] :${IPV6_BRIDGE_PORT:-14380} 已有实例在监听，跳过启动。"
  exit 0
fi

nohup python3 scripts/ipv6-bridge.py >>"$LOG_FILE" 2>&1 &
NEW_PID="$!"
echo "$NEW_PID" > "$PID_FILE"
sleep 0.5
if kill -0 "$NEW_PID" 2>/dev/null; then
  echo "[ipv6-bridge] 已启动 (PID=${NEW_PID}, :${IPV6_BRIDGE_PORT:-14380} -> [${IPV6_BRIDGE_TARGET_HOST}]:${IPV6_BRIDGE_TARGET_PORT:-44380})"
else
  echo "[ipv6-bridge] 启动失败，查看日志：${LOG_FILE}" >&2
  tail -n 20 "$LOG_FILE" >&2 || true
  exit 1
fi
