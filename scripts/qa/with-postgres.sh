#!/usr/bin/env bash
# Run a command against an isolated, socket-only test cluster. Nothing is installed.
set -euo pipefail
if (( $# == 0 )); then echo 'Usage: with-postgres.sh COMMAND [ARG...]' >&2; exit 2; fi
if (( EUID == 0 )); then echo 'Use a non-root test account.' >&2; exit 2; fi
bin=${PG_BINDIR:-$(pg_config --bindir)}
base=$(mktemp -d "${TMPDIR:-/tmp}/mem-pg.XXXXXXXX")
chmod 700 "$base"
export PGDATA="$base/data" PGHOST="$base" PGUSER=postgres PGPORT=5435
unset PGPASSWORD PGSERVICE PGOPTIONS PGDATABASE
cleanup() {
  if [[ -f "$PGDATA/postmaster.pid" ]]; then
    "$bin/pg_ctl" -D "$PGDATA" -m fast -w stop >/dev/null || return 1
  fi
  if [[ -d "$base" && "$base" == */mem-pg.???????? ]]; then rm -rf -- "$base"; fi
}
trap cleanup EXIT
"$bin/initdb" -D "$PGDATA" -U postgres --no-locale -E UTF8 --auth-local=trust --auth-host=reject >/dev/null
# Only the current OS user can reach this socket. No TCP listener and no shared roles.
cat >> "$PGDATA/postgresql.conf" <<'CONF'
listen_addresses = ''
shared_preload_libraries = 'age'
CONF
"$bin/pg_ctl" -D "$PGDATA" -l "$base/server.log" -o "-p $PGPORT -k '$PGHOST'" -w start >/dev/null ||
  { tail -n 10 "$base/server.log" >&2; exit 1; }
export MEMORY_TEST_PG=1 MEMORY_TEST_PG_HOST="$PGHOST" MEMORY_TEST_PG_PORT="$PGPORT"
export MEMORY_TEST_PG_USER=postgres MEMORY_TEST_PG_APP_USER=memory_app
unset MEMORY_TEST_PG_PASSWORD MEMORY_TEST_PG_APP_PASSWORD
"$@"
