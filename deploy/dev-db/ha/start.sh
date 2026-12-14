set -euo pipefail

install -d -o postgres -g postgres -m 700 "$(dirname "$PGDATA")"
install -d -o postgres -g postgres -m 775 /var/run/postgresql
exec gosu postgres patroni /etc/patroni.yml
