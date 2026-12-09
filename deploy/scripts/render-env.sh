#!/usr/bin/env bash
set -euo pipefail

deploy_dir="$(cd "$(dirname "$0")/.." && pwd)"
env_dir="${ENV_DIR:-/opt/apcs/env}"
set -a
. "$deploy_dir/env/common.env"
set +a

secret() {
  gcloud secrets versions access latest --secret="$1" --project="$GCP_PROJECT" --quiet
}

PROD_SECRETS="$(secret apcs-prod-secrets)"
PROD_EXTERNAL="$(secret apcs-prod-external)"
OPS_AUTH="$(secret apcs-ops-auth)"
DEV_SECRETS="$(secret apcs-dev-secrets)"
DEV_MIGRATOR_PASSWORD="$(secret apcs-dev-migrator-password)"
TEST_REPORTS_INGEST_KEY="$(secret test-reports-ingest-key)"
export PROD_SECRETS PROD_EXTERNAL OPS_AUTH DEV_SECRETS DEV_MIGRATOR_PASSWORD TEST_REPORTS_INGEST_KEY

mkdir -p "$env_dir"
chmod 700 "$env_dir"

python3 - "$deploy_dir" "$env_dir" <<'PY'
import hmac
import json
import os
import pathlib
import re
import sys

deploy_dir = pathlib.Path(sys.argv[1])
env_dir = pathlib.Path(sys.argv[2])

values = {}
for line in (deploy_dir / "env" / "common.env").read_text().splitlines():
    if line.strip() and not line.startswith("#"):
        key, _, value = line.partition("=")
        values[key.strip()] = value.strip()
prod_secrets = json.loads(os.environ["PROD_SECRETS"])
prod_external = json.loads(os.environ["PROD_EXTERNAL"])
values.update(prod_external)
values.update(prod_secrets)
values.update(json.loads(os.environ["OPS_AUTH"]))
values.update(json.loads(os.environ["DEV_SECRETS"]))
for name in ("LOGIN_CAPTCHA_PROJECT_ID", "LOGIN_CAPTCHA_SITE_KEY", "LOGIN_CAPTCHA_API_KEY"):
    values.setdefault(name, "")
values["DEV_MIGRATOR_PASSWORD"] = os.environ["DEV_MIGRATOR_PASSWORD"].strip()
values["TEST_REPORTS_INGEST_KEY"] = os.environ["TEST_REPORTS_INGEST_KEY"].strip()
if values.get("JWT_SIGNING_KEY"):
    values["E2E_REPORTS_PROXY_KEY"] = hmac.digest(
        values["JWT_SIGNING_KEY"].encode(), b"apcs/e2e-reports-proxy/v1", "sha256"
    ).hex()

database_connection = prod_secrets.get("APCS_API_DATABASE_CONNECTION_STRING")
if database_connection is not None and (
    not isinstance(database_connection, str) or any(char in database_connection for char in "\r\n")
):
    sys.exit("APCS_API_DATABASE_CONNECTION_STRING must be a single-line connection string")
values["APCS_API_DATABASE_CONNECTION_STRING"] = database_connection or (
    "Host=postgres-prod;Port=5432;Database=apcs;Username=apcs_app;"
    f"Password={values.get('APCS_APP_PASSWORD', '')};Maximum Pool Size=40"
)
optional_api_settings = (
    (prod_secrets, ("ConnectionStrings__ReadReplicaUser", "ConnectionStrings__ReadReplicaAnalytics")),
    (prod_external, ("Instagram__AccessToken", "Instagram__AccountId")),
)
api_settings = []
for source, names in optional_api_settings:
    for name in names:
        value = source.get(name)
        if value is None:
            continue
        if not isinstance(value, str) or any(char in value for char in "\r\n"):
            sys.exit(f"{name} must be a single-line setting")
        api_settings.append(f"{name}={value}\n")

placeholder = re.compile(r"\$\{([A-Z0-9_]+)\}")
missing = set()

def render(text):
    def substitute(match):
        name = match.group(1)
        if name not in values:
            missing.add(name)
            return ""
        return str(values[name])
    return placeholder.sub(substitute, text)

outputs = {}
for template in sorted((deploy_dir / "env").glob("*.env.tpl")):
    name = template.name[: -len(".tpl")]
    target = deploy_dir / ".env" if name == "compose.env" else env_dir / name
    outputs[target] = render(template.read_text())
    if name == "api.env" and api_settings:
        outputs[target] = outputs[target].rstrip("\n") + "\n" + "".join(api_settings)

if missing:
    sys.exit("Secret Manager is missing: " + ", ".join(sorted(missing)))

compose_env = deploy_dir / ".env"
if compose_env.exists():
    kept = [line for line in compose_env.read_text().splitlines() if line.startswith(("API_TAG=", "FE_TAG="))]
    if kept:
        outputs[compose_env] = outputs[compose_env].rstrip("\n") + "\n" + "\n".join(kept) + "\n"

for target, content in outputs.items():
    temporary = target.with_suffix(target.suffix + ".tmp")
    temporary.write_text(content)
    temporary.chmod(0o600)
    temporary.replace(target)
    print(f"rendered {target}")
PY
