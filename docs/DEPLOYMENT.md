# Deployment

The API runs on `vm-apcs-prod` in project `apcs-prod`, zone `asia-southeast1-b`.
The shared dev database spans three dedicated VMs. [`deploy/`](../deploy) holds the
Compose definitions and configuration templates. Keep runtime secrets, database
credentials and TLS keys outside the repository.

## Topology

| Service | Image | Reachable from |
|---|---|---|
| `caddy` | `caddy:2` | Internet, ports 80/443; issues the Let's Encrypt certificate |
| `fe` | `asia-southeast1-docker.pkg.dev/apcs-prod/apcs/apcs-fe:<tag>` | Caddy only |
| `api` | `.../apcs-api:<tag>` (`API/Dockerfile`) | Caddy and `media-worker`; the render VMs at `MEDIA_INTERNAL_BIND:8080` (see *Render VMs*) |
| `media-worker` | `.../apcs-media-worker:<tag>` (`media-worker/Dockerfile`) | nothing; it reads jobs from the Redis stream and calls the API |
| `redis` | `redis:7-alpine`, AOF and password | Docker network only |
| `redis-media` | `redis:7-alpine`, AOF `everysec`, `noeviction`, its own password (`REDIS_MEDIA_PASSWORD`) | Docker network, and the render VMs at `MEDIA_INTERNAL_BIND:6380`; holds only the media job stream |
| `postgres-prod` | `pgvector/pgvector:pg18` | Docker network, and `127.0.0.1:2510` on the VM |
| `postgres-dev` | PostgreSQL 18 with pgvector and TLS, [Patroni failover](../deploy/dev-db/ha/README.md), **own compose project `apcs-dev`** (`deploy/dev-db/compose.yml`) | port 5432 inside the VPC and through IAP, the shared dev database; no release touches it |
| `backup` | built from `deploy/backup` | nothing; runs `pg_dump` nightly |
| `dozzle` | `amir20/dozzle:v11` | `logs.<domain>` behind basic auth; reads the Docker socket read-only |
| `uptime-kuma` | `louislam/uptime-kuma:2` | `status.<domain>` behind basic auth (plus its own login) |

Caddy routes one hostname by path: `/api/*`, `/hubs/*`, and `/health` go to the API, `/internal/*`
answers 404, and everything else goes to the frontend. Frontend and API therefore share an origin,
which the host-only `__Host-apcs_access` cookie and the frontend's server-side session check rely
on. SSE is not buffered (`flush_interval -1`) and long AI calls get a 10-minute timeout.
`api.<domain>` is an alias of `<domain>/api` that serves only the API (for Postman, documentation
and external callbacks): `api.<domain>/auth/login` reaches `/api/auth/login`, while `/health`,
`/hubs/*` and already prefixed `/api/*` paths pass through unchanged. The browser app keeps using
`<domain>/api` so the session cookies stay on one host. The Etsy OAuth callback is set by
`Etsy__OAuthRedirectUri` in `deploy/env/api.env.tpl` (now `https://<domain>/api/etsy/oauth/callback`);
`https://api.<domain>/etsy/oauth/callback` reaches the same route, so switching only needs that value
changed together with the Callback URL registered on the Etsy app.

The API runs exactly one instance: its work queues are in-memory channels, its scheduled jobs have
no distributed lock, and SignalR has no backplane.

Render and export-zip jobs use the stream queue (`MediaQueue__Mode=streams` in `api.env.tpl`,
`MEDIA_QUEUE_MODE=streams` in `media-worker.env.tpl`): a trigger writes each queued job to
`media_job_outbox`, the API publishes it to the stream `apcs:prod:media:jobs` on `redis-media` (kept apart
from the cache Redis so a full cache cannot block job delivery, and the reverse), and the worker
consumes it with the `media-workers` group. Both sides must use the same mode, because the API answers
409 to polling claims while it is in stream mode.

### Render VMs

More media workers can run on their own VMs, in the managed instance group `apcs-render`, scaled by
the custom metric `custom.googleapis.com/apcs/media_queue_load` (queued and due render/export jobs
plus jobs holding a live lease). The files are in [`deploy/render`](../deploy/render).

- A render VM reaches the API at `http://<APP_INTERNAL_HOST>:8080` and the media Redis at
  `<APP_INTERNAL_HOST>:6380` over the VPC (`default-allow-internal`), not through Caddy, which answers
  404 to `/internal/*`. `MEDIA_INTERNAL_BIND` in `deploy/env/common.env` publishes both ports on the
  app VM's internal IP; `127.0.0.1` closes them. The worker accepts plain HTTP only to a private IPv4.
- `deploy/render/start.sh <tag>` renders `media-worker.env` from Secret Manager at boot (the image holds
  no secret) and starts the worker; `start.sh clean` removes the rendered secrets before imaging.
- `deploy/render/media-queue-metric.sh` writes the metric every 30 s, zero included, from the app VM.
  Run one copy, and only while the group is up. The VM's service account needs
  `roles/monitoring.metricWriter`.
- `release.sh` starts `redis-media` with `--no-recreate`, so a change to its published port needs
  `docker compose up -d redis-media` once on the app VM.
- The group runs in `only-scale-out` mode: the worker cancels its job on `SIGTERM`, so a VM removed
  while busy leaves its job to lease recovery. Resize the group to 0 by hand once no job is running.

## Google Cloud resources

Created by `deploy/provision/create-gcp-resources.sh` (idempotent, `gcloud` as a project owner).

| Resource | Purpose |
|---|---|
| Service account `apcs-vm` | attached to the VM: reads the three secrets, pulls images, writes backups |
| Service account `apcs-deployer` | GitHub Actions on a **tag push** of either repository (Workload Identity Federation): pushes images, SSHes in over IAP with OS Login admin |
| Service account `apcs-dev-migrator` | GitHub Actions on a **branch push** of the backend repository: opens an IAP tunnel to port 5432 and reads only `apcs-dev-migrator-password`; cannot SSH |
| Workload identity pool `github`, provider `github-actions` | accepts tokens only from `3h4524/CAPSTONE_BE` and `3h4524/CAPSTONE_FE` for `push` and `workflow_dispatch` (never pull requests); `attribute.repo_ref` = `<repo>@<tag\|branch>` selects the service account |
| Artifact Registry `asia-southeast1/apcs` | images; cleanup keeps the 5 newest versions |
| Secret Manager `apcs-prod-secrets`, `apcs-prod-external`, `apcs-dev-secrets`, `apcs-dev-migrator-password` | all secret values (JSON objects except the last) |
| Bucket `gs://apcs-backups-64e51c` | backups, deleted after 35 days |
| Firewall | `apcs-allow-web` 80/443 from anywhere; `apcs-allow-iap` 22 and 5432 from the IAP range `35.235.240.0/20`; `apcs-db-allow-iap` 22 and 5432 from the IAP range on the DB VM; no rule opens 5432 to the internet (`OPEN_DEV_DB=true` in `create-gcp-resources.sh` brings back `apcs-db-allow-dev-postgres`); the default `default-allow-ssh` and `default-allow-rdp` rules are deleted |
| VM | `e2-standard-2`, Ubuntu 24.04, 64 GB pd-balanced, static IP, OS Login on, no SSH keys in metadata |

No service account key exists anywhere (the organization enforces
`iam.disableServiceAccountKeyCreation`). People reach the VM with
`gcloud compute ssh vm-apcs-prod --zone asia-southeast1-b --tunnel-through-iap --project apcs-prod`;
port 22 is not open to the internet.

## Configuration and secrets

| File | Content |
|---|---|
| `deploy/env/common.env` | non-secret settings shared by scripts and workflows: project, zone, VM, registry, backup bucket, `APP_DOMAIN`, Sonar organization and project key |
| `deploy/env/*.env.tpl` | one template per service; plain values are written in, secrets are `${NAME}` |
| Secret `apcs-prod-secrets` | JSON of generated values nobody edits by hand: database, Redis, JWT and media-worker secrets |
| Secret `apcs-prod-external` | JSON of the external keys people upload as a whole file: Google client ID, SMTP, Cloudinary, PayOS, Gemini, assistant keys (`;`-separated, rotated on rate limits), MiniMax, Etsy, translation, Google Drive token, Discord webhook |
| Secret `apcs-ops-auth` | basic-auth user, password, and the base64 bcrypt hash Caddy checks for `logs.`, `status.`, and `e2e.` |
| Secret `apcs-dev-secrets` | `DEV_POSTGRES_PASSWORD`, `DEV_BACKUP_PASSWORD` |
| Secret `apcs-dev-migrator-password` | the dev database `apcs_migrator` password |
| Secret `sonar-token` | SonarQube Cloud token the deploy workflow reads through `apcs-deployer` (one token analyzes both repositories) |

`deploy/scripts/render-env.sh` runs on the VM at every release: it reads the secrets with the VM's
service account, fills the templates, and writes `/opt/apcs/env/*.env` and `/opt/apcs/deploy/.env`
(mode 600). A name missing from Secret Manager stops the release. To change a secret, add a new
version and redeploy (or run `render-env.sh` and restart the service).

Set `APCS_API_DATABASE_CONNECTION_STRING` in `apcs-prod-secrets` to override the API's database
target. To restore `postgres-prod`, publish a new secret version with that field removed and
recreate the API container with the rendered configuration.

The renderer also copies optional `ConnectionStrings__ReadReplicaUser` and
`ConnectionStrings__ReadReplicaAnalytics` from `apcs-prod-secrets` and `Instagram__AccessToken`
and `Instagram__AccountId` from `apcs-prod-external` into the API environment. Remove dev replica
settings from the latest secret when switching the API back to the production database.

Production-specific settings in `api.env.tpl`: `ASPNETCORE_ENVIRONMENT=Production` (Development
would enable Swagger and the anonymous `/api/dev/*` endpoints), `ASPNETCORE_FORWARDEDHEADERS_ENABLED`
(client IPs from Caddy), the Data Protection key ring on the `keyring` volume (part of the backup;
losing it makes every saved seller API key undecryptable), ONNX models on the `models` volume, the
sellers' ZIP exports on the `exports` volume (`Exports__LocalDirectory=/data/exports`, set in the API image: `/app`
belongs to root and the API runs as `app`, so the default `/app/private-exports` cannot be created), and
the `RateLimiting__*` limits. The OCR text check, the video-quality worker, and admin "Run tests"
need tools the runtime image does not contain and stay disabled.

API instances share rate limit buckets in Redis. Each request costs one token. Signed-in
requests share a bucket per user ID with a capacity of 300 tokens and a refill of 300 tokens
per minute. Set the capacity with `RateLimiting__UserTokenLimit` and the refill rate with
`RateLimiting__UserTokensPerMinute`.
Anonymous requests share a bucket per IP with a capacity of 300 tokens and a refill of 300
tokens per minute. Auth and admin OTP endpoints also use dedicated buckets per IP with capacities
of 20 and 5 tokens and refill rates of 20 and 5 tokens per minute, respectively. Redis only
consumes tokens when every applicable bucket has one available.

An empty bucket returns HTTP 429 with `Retry-After`. If Redis cannot process the limit check, the
API returns HTTP 503, including for anonymous requests.

## Login CAPTCHA

Password sign-in requires typing the six characters in a CAPTCHA image after three consecutive
invalid credential attempts for the same email from the same IP address. The API renders the
image with a system monospace font. The API container includes DejaVu Sans Mono.

Each challenge expires after two minutes. Redis consumes the challenge when the API verifies
an answer and clears the failure count for that email and IP address when the password is
accepted or 15 minutes after the last invalid attempt. The login and CAPTCHA refresh routes
share the auth rate limit.

## Domain

`APP_DOMAIN` in `deploy/env/common.env` and the URLs in the frontend's `deploy/fe.build.env` are the
only places the public host name appears. Until a domain is bought it is `<ip>.sslip.io`, a name that
resolves to the VM's IP so Caddy can still obtain a certificate (the app needs HTTPS: the session
cookies are `Secure`). To move to a real domain:

1. DNS: `A @`, `A www`, `A api`, `A e2e`, `A logs`, `A status` and `A monitor` → `<static IP>`.
2. Change `APP_DOMAIN` (backend) and `APP_DOMAIN`, `NEXT_PUBLIC_API_BASE_URL`, `NEXT_PUBLIC_SITE_URL` (frontend), merge into `production`, tag both repositories.
3. Add `https://<domain>` to the Google OAuth client's authorized JavaScript origins and point the PayOS webhook at `https://<domain>/api/subscriptions/webhooks/payos`.

### E2E reports

`https://e2e.<domain>/` opens the test reports after Caddy's HTTP Basic Auth prompt. Use the
operations credentials from `apcs-ops-auth`. Caddy sends a separate internal key to the report
API and the report events hub after successful authentication. The API grants that key access
to list, view, and delete reports and subscribe to report updates. The deployment script
derives the key from `JWT_SIGNING_KEY` with a dedicated HMAC label and installs it in Caddy and
the API. The E2E workflow submits results to the existing ingestion endpoint on the main domain.

Release the backend with the `all` target to update the API and Caddy. Release the frontend
with the standalone report routes in the same rollout.

## Releasing

```
integration branch ──PR──▶ production ──git tag vX.Y.Z && git push origin vX.Y.Z──▶ deploy-prod.yml
```

To release, tag the head of `production` with the same `vX.Y.Z` in both `3h4524/CAPSTONE_BE` and
`3h4524/CAPSTONE_FE` (GitHub → Releases → Draft a new release → new tag, target `production`, or
`git tag` + `git push`). Both deploy workflows start at once and build in parallel; `release.sh`
takes a lock on the VM, so when both reach the release step the second waits for the first instead
of running alongside it.

There is no approval step: a `v*` tag whose commit is on `production` deploys, and each repository
is tagged on its own (the versions do not have to match). Every release touches only its own part:

| Command on the VM | Run by | Restarts |
|---|---|---|
| `release.sh fe <tag>` | frontend tag | `fe` only |
| `release.sh api <tag>` | backend tag | renders the env files, takes a pre-deploy backup, runs `flyway migrate`, then restarts `api` and `media-worker` only |
| `release.sh infra` | backend tag when `deploy/compose.yml`, `deploy/Caddyfile`, `deploy/backup`, `deploy/postgres` or an infrastructure env template changed since the previous tag, or by hand (`workflow_dispatch`, target `infra`) | recreates Dozzle, Uptime Kuma and the backup container when their definition changed and reloads Caddy in place (deployment files are synced with `rsync --inplace` because Caddy bind-mounts the single `Caddyfile`, and a replaced file would leave it reading the old one; if the mounted copy still differs, Caddy is restarted instead); Postgres and Redis are only started when stopped, never recreated |
| `dev-db.sh up` | by hand | the shared dev database (project `apcs-dev`), only when someone runs it |

`deploy.sh` rolls the image back by itself when the new container does not become healthy. A lock
on the VM makes concurrent releases wait for each other. After a successful release, `deploy.sh`
removes the local `apcs-api`, `apcs-media-worker` or `apcs-fe` images except the current tag and
the previous one (`/opt/apcs/releases/<target>.prev`), so the VM disk does not fill with old
releases. When an API change is needed by the frontend, release the backend first or keep the API
backward compatible.

Migrations are never rolled back. To return to an older release, run the workflow by hand with the
older tag selected as the ref (images are reused, migrations already applied are kept), or run
`deploy/scripts/rollback.sh api` on the VM.

The repository variable `DEV_MIGRATION_BRANCH` names the integration branch whose pushes migrate the
shared dev database (`migrate-dev.yml`). No GitHub secret is needed. Developers also apply
migrations to it themselves with `scripts/Migrate-DevDb.ps1`, so both paths ignore applied
migrations missing from the branch.

### Security gate

A tag deploys only after every check passes; a failure stops the workflow before anything reaches the VM.

| Check | Tool | Blocks the release when |
|---|---|---|
| Code | SonarQube Cloud (free, public repositories), job `sonar` | new code since the previous release has an open security issue (low severity or higher) or an unreviewed security hotspot. The rest of the quality gate (coverage, duplication) is shown in the job summary but does not block |
| Dependencies | `deploy/scripts/security-audit.sh`, job `audit`: `dotnet list API/API.csproj package --vulnerable --include-transitive` and `npm audit --omit=dev` in `media-worker` (GitHub Advisory Database) | a high or critical advisory that is not accepted |
| Images | Trivy, in job `images` before the push | an image has a HIGH or CRITICAL vulnerability that already has a fix, or a leaked secret. Images are pushed only after the scan passes |

- Sonar analyzes only its main branch on the free plan, so the Sonar project's main branch is named
  `production`; `sonar.projectVersion` is the tag and the new-code period is *Previous version*.
- The `sonar` job is skipped with a warning while `SONAR_PROJECT_KEY` in `deploy/env/common.env` is
  empty.
- Accepted vulnerabilities go in `security-acceptances.json` (`package`, `ids` with both the GHSA and
  CVE IDs, `reason`, `expires`). The audit and Trivy read the same file; after `expires` an entry stops
  applying and the release is blocked again. Trivy and the audits use different advisory sources (Trivy
  misses some npm advisories; the audits do not see OS packages or binaries), so both run.
- Pull requests run the same dependency audit plus `trivy fs` on the repository (job `security` in
  `backend-ci.yml`), so a vulnerable package or a committed secret shows up as a red check before the
  release. On a finding the job also posts one comment on the pull request and edits it on later pushes,
  marking it resolved once the check passes. Sonar runs only at release: the free plan analyzes only the `production` branch.
- A rollback (`workflow_dispatch` on an older tag) skips the checks, since that tag already passed
  them.
- Dependabot (`.github/dependabot.yml`) opens weekly update PRs against the integration branch; change
  `target-branch` when a new `merge-version-scN` starts.

## Observability

| Tool | Where | What |
|---|---|---|
| Dozzle | `https://logs.<domain>` | live logs of every container, searchable, grouped by the `dev.dozzle.group` label (`app`, `data`, `edge`, `ops`) |
| Uptime Kuma | `https://status.<domain>` | checks the site, `/health`, the certificate, and the dev database every minute and alerts Discord |
| Cloud Monitoring (Ops Agent on the VM) | Google Cloud console → Monitoring | CPU, memory, disk, network; email alerts from `deploy/provision/create-alerts.sh` (CPU > 90% for 10 min, memory > 90%, disk > 85%) |
| Beszel | `https://monitor.<domain>` with Beszel login | CPU, memory, disk, network, and container metrics for the application VM, database VM, and both database replicas |

Both subdomains share one basic-auth login from the secret `apcs-ops-auth`
(`gcloud secrets versions access latest --secret apcs-ops-auth`). Caddy answers Dozzle's
`/sw.js` itself, without the login, with a worker that unregisters on activation: Dozzle's own service
worker refetches pages without the basic-auth credentials, so Chrome showed a bare
"HTTP ERROR 401" instead of the login prompt. A browser still holding the old worker recovers after one
reload.

### Beszel

The hub runs on `vm-apcs-prod` and shares the production Docker network with Caddy. Create the
`monitor` DNS record pointing to the application VM and sign in at `https://monitor.<domain>` with
your Beszel account. Caddy obtains and renews the TLS certificate.

Open the SSH tunnel for first-admin setup and PocketBase maintenance. These endpoints are served
on the hub's loopback port.

```bash
gcloud compute ssh vm-apcs-prod --project apcs-prod --zone asia-southeast1-b \
  --tunnel-through-iap -- -N -L 8090:127.0.0.1:8090 -o ExitOnForwardFailure=yes
```

Copy [`deploy/beszel/`](../deploy/beszel/) to `/opt/apcs/beszel` on each monitored VM. On
`vm-apcs-prod`, start the production infrastructure first so it creates the `apcs_apcs` network.
Then start the hub from `/opt/apcs/beszel`.

```bash
sudo docker compose --env-file /opt/apcs/deploy/env/common.env -f hub.yml up -d --wait
```

On a fresh installation, create the first admin at `http://localhost:8090` through the SSH tunnel.
Keep the `apcs-beszel_hub_data` Docker volume when upgrading or reinstalling the container. It holds
the account, the hub's SSH key, and metrics.

Copy the public key displayed by **Add System** to `/opt/apcs/beszel/hub.pub` on each monitored VM.
Set `LISTEN=<VM internal IP>:45876` in `/opt/apcs/beszel/agent.env` and run
`sudo docker compose -f agent.yml up -d --wait` from that directory. Add each VM in Beszel with its
internal IP and port `45876`. The hub initiates the connection over the VPC using the configured
SSH key.

Update the compose files in `/opt/apcs/beszel` and run the same Compose commands to deploy a new
Beszel version. For a replica without Docker Hub access, export the versioned agent image with
`docker image save` on the application VM, transfer it over IAP, load it with `docker image load`
on the replica, then run the agent command with `--pull never`. Backend releases sync
`/opt/apcs/deploy`, so keep the running Beszel project in its own directory.

## Databases and roles

Each Postgres container runs `deploy/postgres/init/01-roles.sh` on first start; the dev database
also runs `02-dev-ddl-guard.sh`, which adds the `apcs_guard_dev_ddl` event trigger (function in
schema `apcs_ops`, kept out of `public` so Flyway still sees an empty schema) refusing DDL from
`dev_<name>` sessions that do not come from `scripts/Migrate-DevDb.ps1`. A plain `pg_dump` of the
dev database carries the schema and the trigger along; on production it never fires because no
`dev_<name>` login exists there, and `DROP EVENT TRIGGER apcs_guard_dev_ddl` removes it.

| Role | Rights | Used by |
|---|---|---|
| `postgres` | superuser | operators, from inside the VM |
| `apcs_migrator` | owns the database, DDL | Flyway |
| `apcs_app` (prod) | read/write data | the API |
| `dev_rw` (dev) + `dev_<name>` logins | read/write data; member of `apcs_migrator` with `SET` only, so Flyway can `SET ROLE` to migrate | developers, created with `deploy/scripts/pg-dev-user.sh add <name>` |
| `apcs_backup` | `pg_read_all_data` | the backup container |

Schema changes follow [`migrations/README.md`](../migrations/README.md).

## Backups

The `backup` container runs `deploy/backup/backup.sh` every day at 02:00 (Asia/Ho_Chi_Minh): a
`pg_dump -Fc` of the dev database, the Data Protection key ring, and a Redis snapshot, verified with
`pg_restore --list`, uploaded to the bucket (with the VM's service account) and to Google Drive when
a token is configured, and reported to Discord. It keeps 7 daily and 4 weekly sets; pre-deploy sets
are kept for 30 days. Every Sunday at 03:00, `deploy/scripts/restore-test.sh` restores the latest
dev dump into a throwaway container and reports the result.

Restore with `deploy/scripts/restore-db.sh <prod|dev> <file.dump>` and
`deploy/scripts/restore-keyring.sh <keyring.tgz>`.

## Working against the shared dev database

The dev database is reachable only through IAP. Each developer needs `roles/iap.tunnelResourceAccessor`
and `roles/compute.viewer` on the project, then:

```powershell
gcloud auth login
./scripts/Open-DevDbTunnel.ps1
```

Keep that window open; it forwards `localhost:15432` to port 5432 on `vm-apcs-db`. In `.env`, set
`Host=127.0.0.1;Port=15432` in `ConnectionStrings__DefaultConnection` (the rest of the connection
string stays). `Migrate-DevDb.ps1` reaches the tunnel from its Flyway container through
`host.docker.internal` (Docker Desktop) or the host network (Linux), and
`Start-ReplicaDev.ps1` uses the same primary host.

The shared dev database runs on three VMs managed by [Patroni and etcd](../deploy/dev-db/ha/README.md).
Each VM runs one PostgreSQL server and one etcd member. Only the current leader accepts writes.
Keep all three private addresses in the `Host` field of `APCS_API_DATABASE_CONNECTION_STRING`
while the deployed API targets dev. `WriterDataSource` uses `ReadWrite` and rechecks host state
after five seconds. In-flight work may fail during an election. A single-host IAP tunnel follows
a VM even when its role changes. Check the leader before migrations or manual writes.

Optional read routing uses `ConnectionStrings__ReadReplicaUser` and
`ConnectionStrings__ReadReplicaAnalytics`; omitted values use `DefaultConnection`.
Business repositories stay on `AppDbContext`, including auth, writes and their response
reloads. Explicit `IReadRepository<T>` and `IAnalyticsRepository<T>` queries opt into
replica reads. Read contexts use singleton Npgsql multi-host pools
with `PreferStandby`, host load balancing, and a five-second host-state cache.
Standby preference is applied with `WithTargetSession` after `BuildMultiHost`,
not as a connection-string setting passed to EF's implicit data-source builder.
Include the primary in a read host list to allow fallback when standbys are unavailable.
This does not promote a standby or retry every kind of SQL error on another server.
Read-pool sessions set `default_transaction_read_only=on`, including primary fallback;
this blocks bulk/raw writes which bypass EF `SaveChanges`. Market Insights uses the
analytics pool. Replica connection limits apply per host and per pool, so include
the writer, user-read and analytics pools of every API instance in capacity planning.

Private VM addresses require VPC connectivity. For a developer laptop with gcloud
authenticated and IAP access to the replica VMs' port 5432, run:

```powershell
./scripts/Start-ReplicaDev.ps1
```

The launcher opens local IAP tunnels on 15443 and 15444 and includes all three hosts
in the writer and both read connections for that API process. It leaves `.env` unchanged
and stops tunnels it owns when the launcher exits. Existing listeners on those ports are reused; database connectivity still
needs verification. Each developer uses their own dev login from `.env`.
Launching the API also starts its normal background workers on the shared dev database.
`/health` is a host liveness check and does not verify PostgreSQL or read routing.
`/health/ready` checks the writer and a selected connection from each read pool.
It reports degraded when configured replicas fall back to primary or replay lag exceeds
`Replication:Health:MaximumReplayGapBytes` (default 16 MiB). Its probe budget is
`Replication:Health:TimeoutSeconds` (default 5). Missing optional replica settings
are a healthy primary-only configuration. Configure monitoring to poll readiness;
the check samples selected pool targets rather than enumerating every VM.

The `APCS.Replication` meter exposes `database_read_commands_total`,
`database_read_command_failures_total`, `database_read_command_duration_ms`,
`database_read_probes_total` and `database_replica_replay_gap_bytes`. Command metrics
are tagged with pool and selected host; readiness probes record standby/primary-fallback
outcomes and a replay-byte gap against the writer's sampled WAL LSN. Replay-byte lag
avoids treating an idle primary as lag simply because its last commit was long ago.
Readiness also logs these observations without credentials. Attach a .NET metrics
collector/exporter to consume the meter; these instruments do not themselves add a
public metrics endpoint.

- Every developer's API runs the same background services against the same rows. Claims are
  atomic, so two machines never process one job at once, but a job left unfinished by one machine
  for five minutes is resumed by another.
- Seller API keys are encrypted with the local Data Protection key ring. A key saved from one
  machine cannot be decrypted on another unless the team shares one dev key ring
  (`ApiKeys__KeyRingPath` pointing at the same files on every machine).

## Rebuilding the VM

1. `deploy/provision/create-gcp-resources.sh`.
2. `gcloud compute ssh vm-apcs-prod --tunnel-through-iap --command 'sudo bash -s' < deploy/provision/bootstrap-vm.sh`.
3. Copy `deploy/` and `migrations/` to `/opt/apcs`, run `release.sh infra` and `dev-db.sh up`, restore the latest backups, and tag a release.
