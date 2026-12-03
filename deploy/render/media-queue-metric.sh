#!/usr/bin/env bash
# Writes the media queue load to Cloud Monitoring every 30 s, for the autoscaler of the render VMs.
# Runs on the app VM (deploy user, from /opt/apcs/deploy) while the render group is up; run only one copy:
#   nohup /opt/apcs/deploy/render/media-queue-metric.sh >> /tmp/media-queue-metric.log 2>&1 &
# load = render/export_zip jobs queued, due and with attempts left + jobs holding a live lease. It is written even when 0,
# because the autoscaler needs the value to keep deciding. Needs roles/monitoring.metricWriter for the VM's service account.
set -euo pipefail

deploy_dir="$(cd "$(dirname "$0")/.." && pwd)"
set -a
. "$deploy_dir/env/common.env"
set +a
interval="${INTERVAL_SECONDS:-30}"
metric="custom.googleapis.com/apcs/media_queue_load"

exec 9> /tmp/apcs-media-queue-metric.lock
flock -n 9 || { echo "media-queue-metric.sh is already running" >&2; exit 1; }

query="SELECT count(*) FILTER (WHERE status = 'queued' AND available_at <= now() AND attempt < maximum_attempts)
  + count(*) FILTER (WHERE status = 'leased' AND lease_expires_at > now())
  FROM public.media_jobs WHERE kind IN ('render', 'export_zip')"

load() {
  (cd "$deploy_dir" && docker compose exec -T postgres-prod sh -c 'psql -U "$POSTGRES_USER" -d apcs -tAqc "$0"' "$query")
}

token() {
  curl -fsS -H 'Metadata-Flavor: Google' \
    http://metadata.google.internal/computeMetadata/v1/instance/service-accounts/default/token \
    | python3 -c 'import json, sys; print(json.load(sys.stdin)["access_token"])'
}

write() {
  local now body
  now="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
  body="{\"timeSeries\":[{\"metric\":{\"type\":\"$metric\"},\"resource\":{\"type\":\"global\",\"labels\":{\"project_id\":\"$GCP_PROJECT\"}},\"points\":[{\"interval\":{\"endTime\":\"$now\"},\"value\":{\"int64Value\":\"$1\"}}]}]}"
  curl -fsS -X POST -H "Authorization: Bearer $(token)" -H 'Content-Type: application/json' \
    "https://monitoring.googleapis.com/v3/projects/$GCP_PROJECT/timeSeries" -d "$body" > /dev/null
}

while true; do
  if value="$(load)" && [[ "$value" =~ ^[0-9]+$ ]]; then
    if write "$value"; then echo "$(date -u +%FT%TZ) media_queue_load=$value"
    else echo "$(date -u +%FT%TZ) could not write media_queue_load=$value" >&2; fi
  else
    echo "$(date -u +%FT%TZ) could not read the media queue" >&2
  fi
  sleep "$interval"
done
