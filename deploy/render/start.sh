#!/usr/bin/env bash
# Starts the media worker on a render VM, as root.
#   start.sh [tag]   render the env files from Secret Manager and start the worker. The tag is the argument, else the
#                    instance metadata key apcs-api-tag, else the tag used last. The instance template runs it at boot.
#   start.sh clean   stop the worker and delete the rendered secrets, before the disk is imaged.
set -euo pipefail
export PATH="$PATH:/usr/bin:/snap/bin"

render_dir="$(cd "$(dirname "$0")" && pwd)"
deploy_dir="$(cd "$render_dir/.." && pwd)"
env_dir="${RENDER_ENV_DIR:-/opt/apcs-render/env}"
set -a
. "$deploy_dir/env/common.env"
set +a

compose() { docker compose -f "$render_dir/compose.yml" --env-file "$env_dir/compose.env" "$@"; }

if [[ "${1:-}" == clean ]]; then
  if [[ -f "$env_dir/compose.env" ]]; then compose down; fi
  rm -f "$env_dir/media-worker.env" "$env_dir/compose.env"
  echo "Worker stopped and secrets removed: the disk can be imaged."
  exit 0
fi

metadata() {
  curl -fsS -H 'Metadata-Flavor: Google' \
    "http://metadata.google.internal/computeMetadata/v1/instance/attributes/$1" 2> /dev/null || true
}
tag="${1:-$(metadata apcs-api-tag)}"
[[ -n "$tag" ]] || tag="$(cat "$env_dir/api-tag" 2> /dev/null || true)"
[[ -n "$tag" ]] || { echo "No image tag: pass one, or set the instance metadata key apcs-api-tag" >&2; exit 2; }

install -d -m 700 "$env_dir"
echo "$tag" > "$env_dir/api-tag"

PROD_SECRETS="$(gcloud secrets versions access latest --secret=apcs-prod-secrets --project="$GCP_PROJECT" --quiet)"
PROD_EXTERNAL="$(gcloud secrets versions access latest --secret=apcs-prod-external --project="$GCP_PROJECT" --quiet)"
export PROD_SECRETS PROD_EXTERNAL

# The same template as the worker on the app VM, with the API and the media Redis reached over the VPC.
umask 077
python3 - "$deploy_dir/env/media-worker.env.tpl" "$env_dir/media-worker.env" <<'PY'
import json, os, pathlib, re, sys

values = json.loads(os.environ["PROD_EXTERNAL"])
values.update(json.loads(os.environ["PROD_SECRETS"]))
missing = set()

def substitute(match):
    name = match.group(1)
    if name not in values:
        missing.add(name)
        return ""
    return str(values[name])

text = re.sub(r"\$\{([A-Z0-9_]+)\}", substitute, pathlib.Path(sys.argv[1]).read_text())
if missing:
    sys.exit("Secret Manager is missing: " + ", ".join(sorted(missing)))
host = os.environ["APP_INTERNAL_HOST"]
if "@redis-media:6379" not in text:
    sys.exit("media-worker.env.tpl no longer points at redis-media:6379: update deploy/render/start.sh")
text = text.replace("@redis-media:6379", f"@{host}:6380").rstrip("\n")
text += f"\nAPCS_API_URL=http://{host}:8080\n"
pathlib.Path(sys.argv[2]).write_text(text)
PY
printf 'REGISTRY=%s\nAPI_TAG=%s\nRENDER_ENV_DIR=%s\n' "$REGISTRY" "$tag" "$env_dir" > "$env_dir/compose.env"

# The base image already holds the worker image, so a new VM only pulls when the tag changed.
if ! docker image inspect "$REGISTRY/apcs-media-worker:$tag" > /dev/null 2>&1; then
  gcloud auth configure-docker "${REGISTRY%%/*}" --quiet > /dev/null
  compose pull --quiet
fi
compose up -d
echo "Media worker $tag started on $(hostname), API and Redis at $APP_INTERNAL_HOST"
