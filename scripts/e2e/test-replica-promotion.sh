#!/usr/bin/env bash
set -euo pipefail

script=$(cd "$(dirname "$0")/.." && pwd)/Promote-Replica.ps1
work=$(mktemp -d /tmp/apcs-promotion.XXXXXXXX)
cleanup() {
  for node in standby primary; do
    if [[ -f "$work/$node/postmaster.pid" ]]; then
      pg_ctl -D "$work/$node" -m fast -w stop || return 1
    fi
  done
  rm -r -- "$work"
}
trap cleanup EXIT

unset PGSERVICE PGHOSTADDR PGOPTIONS
export PGUSER=postgres PGDATABASE=postgres PGPORT=5432
mkdir "$work/socket" "$work/replica-socket"
initdb -D "$work/primary" -U postgres --no-sync --auth-local=trust --auth-host=reject >/dev/null
start_node() {
  pg_ctl -D "$work/$1" -l "$work/$1.log" -w start \
    -o "-c listen_addresses='' -k $work/$2 -c cluster_name=$3"
}
promote() {
  APCS_PROMOTION_CONNECTION_STRING="host=$work/$1 port=5432 user=postgres dbname=postgres" \
    pwsh -NoProfile -NonInteractive -File "$script" -ReplicaName test -Confirm -WaitSeconds 10
}
expect_refusal() {
  if promote "$1" >"$work/refusal" 2>&1 || ! grep -Fq "$2" "$work/refusal"; then
    cat "$work/refusal" >&2
    exit 1
  fi
}

start_node primary socket test
expect_refusal socket 'already read-write'
pg_basebackup -h "$work/socket" -D "$work/standby" -R -X stream -c fast
start_node standby replica-socket apcs-dev
pg_ctl -D "$work/primary" -m fast -w stop
expect_refusal replica-socket 'Patroni manages the dev cluster'
psql -XAt -h "$work/replica-socket" -c 'SELECT pg_is_in_recovery()' | grep -qx t
pg_ctl -D "$work/standby" -m fast -w stop
start_node standby replica-socket test
promote replica-socket
psql -XAt -h "$work/replica-socket" -c 'SHOW transaction_read_only' | grep -qx off
