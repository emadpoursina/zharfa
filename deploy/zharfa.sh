#!/usr/bin/env bash
# Start, stop and inspect the Zharfa Demo 1 stack (macOS / Linux).
#
#   ./deploy/zharfa.sh up       build (if needed) and start in the background
#   ./deploy/zharfa.sh down     stop; database data is kept
#   ./deploy/zharfa.sh restart  rebuild and restart everything
#   ./deploy/zharfa.sh status   show container status
#   ./deploy/zharfa.sh logs     follow API logs (Ctrl+C to stop)
#   ./deploy/zharfa.sh reset    stop AND delete the database (asks first)
#   ./deploy/zharfa.sh backup   back up the database now (file in ZHARFA_BACKUP_DIR)
#   ./deploy/zharfa.sh backups  list backup files, newest first
#   ./deploy/zharfa.sh restore <file>  restore a backup (asks first; backs up the current data before)
#
# In demo mode, up/restart also start the Mabna simulator (when present) and
# include docker-compose.purchasing-dev.yml so purchasing KPIs have a source map.
set -euo pipefail

cd "$(dirname "$0")/.."

# Compose interpolates every service before running any subcommand, so the
# required app-level variables must resolve even for down/status/reset. Those
# commands never create containers, so fill in placeholders when the values are
# unset: stopping or inspecting the stack must not depend on a complete .env.
stop_env() {
  export ZHARFA_DATA_MODE="${ZHARFA_DATA_MODE:-demo}"
  export POSTGRES_PASSWORD="${POSTGRES_PASSWORD:-unused-by-down}"
}

require_env() {
  if [ ! -f deploy/.env ]; then
    echo "deploy/.env is missing." >&2
    echo "Create it with: cp deploy/.env.example deploy/.env  (then set POSTGRES_PASSWORD)" >&2
    exit 1
  fi
}

# Read ZHARFA_DATA_MODE from deploy/.env (last assignment wins). Empty when unset.
env_data_mode() {
  if [ ! -f deploy/.env ]; then
    echo ""
    return
  fi
  sed -n 's/^ZHARFA_DATA_MODE=//p' deploy/.env | tail -n 1 | tr -d '\r' | tr -d ' '
}

# Build the compose file list for this command. Demo mounts the simulator source
# map via purchasing-dev; production never does (real map stays in mabna-config).
compose_files() {
  local mode="${1:-}"
  FILES=(-f deploy/docker-compose.yml)
  if [ -f deploy/docker-compose.9router.yml ]; then
    FILES+=(-f deploy/docker-compose.9router.yml)
  fi
  if [ "$mode" = "demo" ] && [ -f deploy/docker-compose.purchasing-dev.yml ]; then
    # Precheck the MERGED simulator map the dev override mounts (Phase 8: one file — the
    # purchase example plus the sales example). Build steps: README §3 "Gitignored outputs".
    if [ ! -f deploy/mabna-sim/generated/source-map.json ] \
      || [ ! -f deploy/mabna-sim/generated/allowlist.txt ]; then
      echo "demo mode needs the Mabna simulator's MERGED map and allowlist (one file each):" >&2
      echo "  deploy/mabna-sim/generated/source-map.json   (purchase example + sales example, deep-merged)" >&2
      echo "  deploy/mabna-sim/generated/allowlist.txt" >&2
      echo "Build them from the committed Sim* examples (deploy/mabna-sim/README.md, §3 \"Gitignored outputs\"):" >&2
      echo "  mkdir -p deploy/mabna-sim/generated" >&2
      echo "  jq -s '.[0] * .[1]' deploy/mabna-sim/example/purchase-source-map.example.json deploy/mabna-sim/example/sales-source-map.example.json > deploy/mabna-sim/generated/source-map.json" >&2
      echo "  cat deploy/mabna-sim/example/purchase-allowlist.example.txt deploy/mabna-sim/example/sales-allowlist.example.txt > deploy/mabna-sim/generated/allowlist.txt" >&2
      echo "Upgrading a Release 1 checkout? Your old generated/purchase-source-map.json is the purchase half:" >&2
      echo "merge it with the sales example into generated/source-map.json (or rename it, then add the" >&2
      echo "sales entities) per the same README section. No committed file reads the old name anymore." >&2
      exit 1
    fi
    FILES+=(-f deploy/docker-compose.purchasing-dev.yml)
  fi
}

compose() { docker compose "${FILES[@]}" "$@"; }

# Offline simulator for demo purchasing sync. Separate compose project; left
# running on down so its volume is not tied to the main stack lifecycle.
start_mabna_sim_if_demo() {
  local mode="$1"
  if [ "$mode" != "demo" ] || [ ! -f deploy/docker-compose.mabna-sim.yml ]; then
    return 0
  fi
  echo "Starting Mabna simulator (demo)…"
  docker compose -f deploy/docker-compose.mabna-sim.yml up -d
}

case "${1:-up}" in
  up)
    require_env
    mode="$(env_data_mode)"
    compose_files "$mode"
    start_mabna_sim_if_demo "$mode"
    compose up --build -d
    port="$(sed -n 's/^ZHARFA_PORT=//p' deploy/.env | tail -n 1 | tr -d '\r')"
    echo ""
    echo "Zharfa is starting. Open http://localhost:${port:-8080}"
    if [ "$mode" = "demo" ]; then
      echo "Demo purchasing uses the simulator map. Pick a Jalali month with seed data (e.g. 1405-08),"
      echo "or run Sync now from تنظیمات ← همگام‌سازی داده after the simulator is healthy."
    fi
    ;;
  restart)
    require_env
    mode="$(env_data_mode)"
    compose_files "$mode"
    start_mabna_sim_if_demo "$mode"
    compose up --build -d --force-recreate
    ;;
  down)
    stop_env
    mode="$(env_data_mode)"
    compose_files "${mode:-demo}"
    compose down
    ;;
  status)
    stop_env
    mode="$(env_data_mode)"
    compose_files "${mode:-demo}"
    compose ps
    ;;
  logs)
    mode="$(env_data_mode)"
    compose_files "${mode:-demo}"
    compose logs -f api
    ;;
  reset)
    stop_env
    mode="$(env_data_mode)"
    compose_files "${mode:-demo}"
    read -r -p "This deletes the Zharfa database volume. Type 'yes' to continue: " answer
    if [ "$answer" = "yes" ]; then
      compose down -v
      echo "Database removed. Run './deploy/zharfa.sh up' to start fresh."
    else
      echo "Cancelled."
    fi
    ;;
  backup)
    require_env
    mode="$(env_data_mode)"
    compose_files "$mode"
    compose exec -T backup sh /tmp/backup-agent.sh once manual
    ;;
  backups)
    require_env
    mode="$(env_data_mode)"
    compose_files "$mode"
    compose exec -T backup sh /tmp/backup-agent.sh list
    ;;
  restore)
    require_env
    file="${2:-}"
    if [ -z "$file" ]; then
      echo "Usage: $0 restore <zharfa-....dump>   (see: $0 backups)" >&2
      exit 1
    fi
    mode="$(env_data_mode)"
    compose_files "$mode"
    read -r -p "This replaces the Zharfa database with $file. Type 'yes' to continue: " answer
    if [ "$answer" != "yes" ]; then
      echo "Cancelled."
      exit 0
    fi
    echo "Backing up the current data first…"
    compose exec -T backup sh /tmp/backup-agent.sh once pre-restore
    compose stop api
    if compose exec -T backup sh /tmp/backup-agent.sh restore "$file"; then
      compose start api
      echo "Restored $file."
    else
      compose start api
      echo "Restore failed; the database was left as it was (single transaction)." >&2
      exit 1
    fi
    ;;
  *)
    echo "Usage: $0 {up|down|restart|status|logs|reset|backup|backups|restore <file>}" >&2
    exit 1
    ;;
esac
