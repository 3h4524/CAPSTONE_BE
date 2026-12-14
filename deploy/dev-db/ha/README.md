# Shared dev database failover

| Patroni member | VM |
| --- | --- |
| db0 | vm-apcs-db |
| db1 | vm-apcs-db-replica-1 |
| db2 | vm-apcs-db-replica-2 |

Roles can move. Every VM has its own `apcs-dev` Compose project, PostgreSQL volume
`apcs_pg_ha` and etcd volume `apcs_etcd_ha`. Patroni uses the majority of the three
etcd members to elect a leader. Strict synchronous replication requires one standby
to acknowledge writes. Loss of two members can block writes. The API's `/health`
only checks the process. Use `/health/ready` on the API's internal port and verify
the cluster as well.

## Check the cluster

On any live member run

```bash
sudo docker exec -u postgres apcs-dev-postgres-dev-1 patronictl -c /etc/patroni.yml list
```

Expect one running leader, one synchronous standby and a third streaming replica.
Check that both followers catch up on the leader's timeline. For a planned exercise,
confirm that all members are healthy and that the selected host is the leader.
During the outage some requests can fail. On that host run

```bash
ha() {
  sudo docker compose -p apcs-dev --env-file /opt/apcs/env/ha/node.env \
    -f /opt/apcs/ha/compose.yml "$@"
}
ha stop postgres-dev
```

Leave etcd running. Check the election from another member and verify the API
returns to readiness without restarting. Run `ha start postgres-dev` on the stopped
host and wait for it to rejoin as a streaming replica. The existing wrapper on
`vm-apcs-db` also accepts `start` and `stop` through `deploy/dev-db/compose.yml`.
A returning host stays a follower. To move writes back use `patronictl switchover`
with the current leader and a fully caught-up synchronous candidate. Never call
`pg_promote` directly on this cluster. If rewind fails, preserve the volume and
investigate divergence before reinitializing anything.

## Test the manual promotion guard locally

Run `scripts/e2e/test-replica-promotion.sh` as a non-root user with Bash, PowerShell
7 and PostgreSQL 18 server and client tools on PATH. It starts a disposable primary
and standby on private Unix sockets, verifies refusal on a primary and on a standby
with the managed cluster name, and promotes an unmanaged standby after stopping its
primary. It uses no shared database credentials.

## Install from an existing PostgreSQL 18 primary

1. Verify the authoritative database, a recoverable backup, data checksums or
   WAL hints, and working credentials for `postgres` and `replicator`. Preserve any
   divergent histories separately. Disable automatic restart on the legacy
   replicas and stop them. Keep their volumes offline. Starting the previous
   standalone containers can reintroduce independent writers.
2. Build `docker build -t apcs-patroni:4.1.5 deploy/dev-db/ha` with the same
   pgvector base image as the source database. Distribute this image and the
   etcd image named in `compose.yml` to all three hosts. Restrict TCP 2379, 2380
   and 8008 to cluster peers and TCP 5432 to authorized clients and peers.
3. Run `deploy/dev-db/ha/prepare.sh NEW_DIRECTORY DB0_IP DB1_IP DB2_IP` once
   outside the repository. Keep the CA signing key offline. Copy each member's
   own directory to `/opt/apcs/env/ha` on that member. Leave the parent directory
   root-only and set ownership of the `tls` subtree to the image's postgres UID
   and GID (999:999). Renew node certificates before their 825-day expiry using
   the same CA. Store `PATRONI_SUPERUSER_PASSWORD` and
   `PATRONI_REPLICATION_PASSWORD` in a root-only `auth.env` in that directory,
   one raw assignment per line. Use the existing role passwords.
4. Install this directory's `compose.yml` at `/opt/apcs/ha/compose.yml` on each VM.
   Create a fresh `apcs_pg_ha` Docker volume on each host. Start only
   `ha up -d --no-deps etcd` on each host and confirm all three endpoints are
   healthy with `etcdctl endpoint health --cluster` using the member TLS files.
5. During a maintenance window, stop the standalone source cleanly and confirm
   `pg_controldata` reports a clean shutdown. On db0 copy the stopped source's
   `18/docker` data directory with ownership and permissions intact to the same
   path in the new volume. Patroni runs as `postgres` from startup. Ensure that
   user owns `18` and `18/docker` in the copied volume with mode 0700. Keep the
   source volume offline. Leave both new replica volumes empty. Run
   `ha up -d --no-deps postgres-dev` on db0 first. Wait for
   leadership, then run it on both remaining hosts so Patroni clones the leader.
   Empty-cluster initialization is disabled. Writes can wait for the first sync
   standby. Bootstrap settings apply only when initializing the DCS.
6. For the db0 wrapper set `DEV_DB_COMPOSE=/opt/apcs/ha/compose.yml` and include
   the node's `node.env` assignments in `/opt/apcs/deploy/.env`. Keep these settings
   when replacing the VM. Verify the resolved Compose volumes before `up`.
   The default standalone profile is only for installations without HA.
7. After verifying replication, configure the API writer with all three hosts
   using `Host=db0-ip,db1-ip,db2-ip;Port=5432` and its existing database, TLS
   and account settings. Persist the change in Secret Manager and recreate the
   API once with the updated environment. Subsequent elections need no API restart.

See [Patroni's migration guide](https://patroni.readthedocs.io/en/latest/existing_data.html)
and [synchronous replication modes](https://patroni.readthedocs.io/en/latest/replication_modes.html).
