#!/usr/bin/env bash
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
AUTH_SECRET="${AUTH_SECRET:-spacebattle-cluster-dev-secret-change-me}"
ADMIN_USER="${ADMIN_USER:-admin}"
ADMIN_PASSWORD="${ADMIN_PASSWORD:-admin123}"
NODE1_PORT="${NODE1_PORT:-5001}"
NODE2_PORT="${NODE2_PORT:-5002}"
NO_UI=0

for arg in "$@"; do
  case "$arg" in
    --no-ui)
      NO_UI=1
      ;;
    *)
      echo "Unknown option: $arg" >&2
      exit 1
      ;;
  esac
done

PIDS=()

cleanup() {
  for pid in "${PIDS[@]:-}"; do
    if [ -n "$pid" ] && kill -0 "$pid" 2>/dev/null; then
      kill "$pid" 2>/dev/null || true
    fi
  done
  wait 2>/dev/null || true
}

trap cleanup SIGINT SIGTERM EXIT

wait_for_health() {
  local name="$1"
  local url="$2/health"
  local attempts=60
  local i=1
  while [ "$i" -le "$attempts" ]; do
    if curl -fsS "$url" >/dev/null 2>&1; then
      echo "$name is ready at $2"
      return 0
    fi
    sleep 0.5
    i=$((i + 1))
  done
  echo "$name failed to become ready at $url" >&2
  return 1
}

dotnet build "$ROOT/SpaceBattle/SpaceBattle.Server/SpaceBattle.Server.csproj"

dotnet run --no-build --project "$ROOT/SpaceBattle/SpaceBattle.Server/SpaceBattle.Server.csproj" -- \
  --urls "http://127.0.0.1:${NODE1_PORT}" \
  --node-name node-1 \
  --require-auth \
  --auth-secret "$AUTH_SECRET" \
  --admin-user "$ADMIN_USER" \
  --admin-password "$ADMIN_PASSWORD" &
PIDS+=($!)

dotnet run --no-build --project "$ROOT/SpaceBattle/SpaceBattle.Server/SpaceBattle.Server.csproj" -- \
  --urls "http://127.0.0.1:${NODE2_PORT}" \
  --node-name node-2 \
  --require-auth \
  --auth-secret "$AUTH_SECRET" \
  --admin-user "$ADMIN_USER" \
  --admin-password "$ADMIN_PASSWORD" &
PIDS+=($!)

wait_for_health "node-1" "http://127.0.0.1:${NODE1_PORT}"
wait_for_health "node-2" "http://127.0.0.1:${NODE2_PORT}"

if [ "$NO_UI" -eq 0 ]; then
  npm --prefix "$ROOT/dashboard" run dev &
  PIDS+=($!)
fi

wait
