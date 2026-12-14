FROM pgvector/pgvector:pg18

RUN apt-get update && apt-get install -y --no-install-recommends python3-venv \
    && python3 -m venv /opt/patroni \
    && /opt/patroni/bin/pip install --no-cache-dir 'patroni[etcd3]==4.1.5' 'psycopg[binary]==3.3.10' \
    && rm -rf /var/lib/apt/lists/*

ENV PATH="/opt/patroni/bin:${PATH}"
COPY patroni.yml /etc/patroni.yml
COPY start.sh /usr/local/bin/start-ha
ENTRYPOINT ["bash", "/usr/local/bin/start-ha"]
