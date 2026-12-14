#!/usr/bin/env bash
set -euo pipefail
umask 077

if [[ $# -ne 4 ]]; then
  echo "Usage: prepare.sh NEW_DIRECTORY DB_IP REPLICA_1_IP REPLICA_2_IP" >&2
  exit 2
fi

output=$1
shift
python3 - "$@" <<'PY'
import ipaddress, sys
addresses = {ipaddress.IPv4Address(value) for value in sys.argv[1:]}
if len(addresses) != 3 or not all(ip.is_private for ip in addresses):
    sys.exit("Expected three distinct private IPv4 addresses")
PY
mkdir "$output"
hba=$(dirname "$0")/../../postgres/dev-pg_hba.conf
hosts=("$@")
token=$(openssl rand -hex 16)
cluster=()
endpoints=()
for i in 0 1 2; do
  cluster+=("db$i=https://${hosts[i]}:2380")
  endpoints+=("${hosts[i]}:2379")
done

openssl req -new -x509 -newkey ec -pkeyopt ec_paramgen_curve:prime256v1 -nodes \
  -keyout "$output/ca.key" -out "$output/ca.crt" -days 3650 -subj /CN=apcs-dev-ha
for i in 0 1 2; do
  path="$output/db$i"
  mkdir -p "$path/tls"
  ip=${hosts[i]}
  cp "$output/ca.crt" "$path/tls/"
  openssl req -new -newkey ec -pkeyopt ec_paramgen_curve:prime256v1 -nodes \
    -keyout "$path/tls/node.key" -out "$path/node.csr" -subj "/CN=db$i"
  openssl x509 -req -days 825 -in "$path/node.csr" -CA "$output/ca.crt" -CAkey "$output/ca.key" \
    -CAcreateserial -out "$path/tls/node.crt" -extfile <(printf 'subjectAltName=IP:%s\nextendedKeyUsage=serverAuth,clientAuth\n' "$ip")
  rm "$path/node.csr"
  {
    printf "hostssl replication replicator 127.0.0.1/32 scram-sha-256\n"
    for peer in "${hosts[@]}"; do
      printf 'hostssl replication replicator %s/32 scram-sha-256\n' "$peer"
    done
    cat "$hba"
  } > "$path/tls/pg_hba.conf"
  (
    IFS=,
    printf 'HA_NAME=db%s\nHA_IP=%s\nHA_TOKEN=%s\nHA_CLUSTER=%s\nHA_ENDPOINTS=%s\n' \
      "$i" "$ip" "$token" "${cluster[*]}" "${endpoints[*]}"
  ) > "$path/node.env"
done
