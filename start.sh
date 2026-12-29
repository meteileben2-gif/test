#!/usr/bin/env bash
set -euo pipefail
cd /app

export GODOT_PORT="${GODOT_PORT:-9080}"
PCK="/tmp/hello-neighbor-v8.pck"

if [[ ! -f "$PCK" ]]; then
  gzip -dc /app/game/hello-neighbor.pck.gz > "$PCK"
fi

./game/godot --headless --main-pack "$PCK" -- --render-server &
GODOT_PID=$!

node /app/proxy.js &
PROXY_PID=$!

cleanup() {
  kill "$GODOT_PID" "$PROXY_PID" 2>/dev/null || true
  wait "$GODOT_PID" "$PROXY_PID" 2>/dev/null || true
}
trap cleanup EXIT INT TERM

# If either process exits, stop the other so Render can restart the service.
wait -n "$GODOT_PID" "$PROXY_PID"
