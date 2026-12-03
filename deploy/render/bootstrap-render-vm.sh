#!/usr/bin/env bash
# Installs Docker and the Google Cloud CLI on the base VM whose disk becomes the render image.
#   gcloud compute ssh apcs-render-base --zone asia-southeast1-b --tunnel-through-iap --command 'sudo bash -s' < deploy/render/bootstrap-render-vm.sh
set -euo pipefail

[[ "$(id -u)" -eq 0 ]] || { echo "Run as root" >&2; exit 1; }
export DEBIAN_FRONTEND=noninteractive
apt-get update -q
apt-get install -yq ca-certificates curl gnupg python3

install -m 0755 -d /etc/apt/keyrings
if [[ ! -f /etc/apt/sources.list.d/google-cloud-sdk.list ]]; then
  curl -fsSL --proto '=https' --tlsv1.2 https://packages.cloud.google.com/apt/doc/apt-key.gpg | gpg --dearmor -o /etc/apt/keyrings/cloud.google.gpg
  echo "deb [signed-by=/etc/apt/keyrings/cloud.google.gpg] https://packages.cloud.google.com/apt cloud-sdk main" \
    > /etc/apt/sources.list.d/google-cloud-sdk.list
fi
if ! command -v docker > /dev/null; then
  curl -fsSL --proto '=https' --tlsv1.2 https://download.docker.com/linux/ubuntu/gpg -o /etc/apt/keyrings/docker.asc
  chmod a+r /etc/apt/keyrings/docker.asc
  echo "deb [arch=$(dpkg --print-architecture) signed-by=/etc/apt/keyrings/docker.asc] https://download.docker.com/linux/ubuntu $(. /etc/os-release && echo "$VERSION_CODENAME") stable" \
    > /etc/apt/sources.list.d/docker.list
fi
apt-get update -q
apt-get install -yq google-cloud-cli docker-ce docker-ce-cli containerd.io docker-compose-plugin
systemctl enable --now docker

install -d -m 755 /opt/apcs-render
install -d -m 700 /opt/apcs-render/env
echo "Render VM bootstrapped. Copy deploy/ to /opt/apcs-render/deploy, then run /opt/apcs-render/deploy/render/start.sh <tag>"
