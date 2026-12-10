#!/bin/sh
# Zharfa database backup agent (PRD F18 AC5). Runs in the `backup` service of
# deploy/docker-compose.yml, on the same PostgreSQL image as the database, so
# pg_dump / pg_restore always match the server version.
#
#   backup-agent.sh serve            answer API requests (default; the service command)
#   backup-agent.sh once [reason]    make one backup now (helper: zharfa.sh/ps1 backup)
#   backup-agent.sh list             list backup files, newest first
#   backup-agent.sh restore <file>   restore a backup into the Zharfa database (API must be stopped)
#   backup-agent.sh restore-replace <file>
#                                    replace the whole database with a backup (API must be stopped);
#                                    used by the release updater's rollback (deploy/release/zharfa.ps1)
#
# The API asks for a backup by writing /backups/.requests/<id>.req (content: the
# reason, e.g. pre-sync or manual); the agent answers with <id>.done (the file name)
# or <id>.failed. Files: /backups/zharfa-<yyyymmdd-HHMMSS>-<reason>.dump (pg_dump
# custom format). The newest BACKUP_KEEP files are kept (default 10).
#
# Connection: PGHOST, PGUSER, PGPASSWORD, PGDATABASE from the environment. No
# password is ever written to a file or printed.
set -u

DIR=/backups
REQ="$DIR/.requests"
KEEP="${BACKUP_KEEP:-10}"

prepare() {
  mkdir -p "$REQ"
  # The API container writes requests under another user id.
  chmod 0777 "$REQ" 2>/dev/null || true
}

# make_backup <reason> -> prints the file name on success, returns non-zero on failure
make_backup() {
  reason=$(printf '%s' "${1:-manual}" | tr -cd 'a-z-' | cut -c1-30)
  [ -n "$reason" ] || reason=manual
  name="zharfa-$(date +%Y%m%d-%H%M%S)-$reason.dump"
  # A second backup in the same second gets a suffix instead of overwriting.
  n=1
  while [ -e "$DIR/$name" ]; do
    name="zharfa-$(date +%Y%m%d-%H%M%S)-$reason-$n.dump"
    n=$((n + 1))
  done
  if pg_dump --format=custom --no-owner --file="$DIR/$name.part" >/dev/null 2>"$DIR/.last-error"; then
    mv "$DIR/$name.part" "$DIR/$name"
    chmod 0644 "$DIR/$name" 2>/dev/null || true
    rm -f "$DIR/.last-error"
    prune
    printf '%s\n' "$name"
    return 0
  fi
  rm -f "$DIR/$name.part"
  echo "backup failed: $(head -c 300 "$DIR/.last-error" 2>/dev/null)" >&2
  return 1
}

# Keep the newest $KEEP dumps.
prune() {
  ls -1t "$DIR"/zharfa-*.dump 2>/dev/null | tail -n +"$((KEEP + 1))" | while read -r old; do
    rm -f "$old"
  done
}

serve() {
  prepare
  echo "backup agent: serving requests in $REQ (keep $KEEP)"
  while true; do
    for r in "$REQ"/*.req; do
      [ -e "$r" ] || continue
      id=$(basename "$r" .req)
      reason=$(head -c 40 "$r" 2>/dev/null)
      if out=$(make_backup "$reason"); then
        printf '%s\n' "$out" > "$REQ/$id.tmp" && mv "$REQ/$id.tmp" "$REQ/$id.done"
        echo "backup agent: $out"
      else
        echo failed > "$REQ/$id.tmp" && mv "$REQ/$id.tmp" "$REQ/$id.failed"
      fi
      chmod 0666 "$REQ/$id".* 2>/dev/null || true
      rm -f "$r"
    done
    # Markers the API never collected (it timed out) are removed after a day.
    find "$REQ" -type f -mmin +1440 -exec rm -f {} + 2>/dev/null
    sleep 1
  done
}

restore() {
  file=$(basename "${1:-}")
  case "$file" in
    zharfa-*.dump) ;;
    *) echo "usage: backup-agent.sh restore zharfa-<...>.dump" >&2; exit 2 ;;
  esac
  if [ ! -f "$DIR/$file" ]; then
    echo "no such backup: $file" >&2
    exit 2
  fi
  echo "restoring $file into database $PGDATABASE ..."
  pg_restore --clean --if-exists --no-owner --single-transaction --dbname="$PGDATABASE" "$DIR/$file"
}

# Rollback restore: unlike `restore`, the result holds nothing the backup does not
# (a failed update may have created tables that `pg_restore --clean` would leave behind,
# and a later migration would then trip over them). The backup is restored into a new
# database first; only when that succeeded is it swapped in by renaming, so a failed
# restore leaves the current database as it was. The replaced database is kept as
# <db>_replaced until the next restore-replace, for diagnosis.
restore_replace() {
  file=$(basename "${1:-}")
  case "$file" in
    zharfa-*.dump) ;;
    *) echo "usage: backup-agent.sh restore-replace zharfa-<...>.dump" >&2; exit 2 ;;
  esac
  if [ ! -f "$DIR/$file" ]; then
    echo "no such backup: $file" >&2
    exit 2
  fi
  db="$PGDATABASE"
  staging="${db}_restore"
  replaced="${db}_replaced"
  admin() { psql --no-psqlrc -v ON_ERROR_STOP=1 -q -d postgres "$@"; }
  echo "restoring $file into a new database ..."
  admin -c "DROP DATABASE IF EXISTS \"$staging\" WITH (FORCE)" || exit 1
  admin -c "CREATE DATABASE \"$staging\" TEMPLATE template0" || exit 1
  if ! pg_restore --no-owner --single-transaction --dbname="$staging" "$DIR/$file"; then
    admin -c "DROP DATABASE IF EXISTS \"$staging\" WITH (FORCE)"
    echo "restore failed; database $db left as it was" >&2
    exit 1
  fi
  echo "swapping the restored database in ..."
  admin -c "DROP DATABASE IF EXISTS \"$replaced\" WITH (FORCE)" || exit 1
  admin -c "SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = '$db' AND pid <> pg_backend_pid()" >/dev/null || exit 1
  admin -c "ALTER DATABASE \"$db\" RENAME TO \"$replaced\"" || exit 1
  if ! admin -c "ALTER DATABASE \"$staging\" RENAME TO \"$db\""; then
    admin -c "ALTER DATABASE \"$replaced\" RENAME TO \"$db\""
    echo "swap failed; database $db left as it was" >&2
    exit 1
  fi
  echo "restored $file (previous database kept as $replaced)"
}

case "${1:-serve}" in
  serve) serve ;;
  once) prepare; make_backup "${2:-manual}" ;;
  list) ls -1t "$DIR"/zharfa-*.dump 2>/dev/null | while read -r f; do
          printf '%s  %s bytes\n' "$(basename "$f")" "$(wc -c < "$f" | tr -d ' ')"
        done ;;
  restore) restore "${2:-}" ;;
  restore-replace) restore_replace "${2:-}" ;;
  *) echo "usage: backup-agent.sh {serve|once [reason]|list|restore <file>|restore-replace <file>}" >&2; exit 2 ;;
esac
