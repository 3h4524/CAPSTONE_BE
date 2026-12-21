# 04 — Docker Compose & Caddy (`CAPSTONE_BE/deploy/`)

## Cấu trúc thư mục

```
deploy/
├── compose.yml
├── Caddyfile
├── .env.example              # APP_DOMAIN, ACME_EMAIL, API_TAG, FE_TAG, MEDIA_WORKER_TAG
├── env/                      # *.example, bản thật nằm ở /opt/apcs/env trên VM (không commit)
│   ├── api.env.example
│   ├── media-worker.env.example
│   ├── postgres-prod.env.example
│   ├── postgres-dev.env.example
│   ├── redis.env.example
│   └── backup.env.example
├── postgres/
│   ├── prod/init/01-roles.sh
│   ├── dev/init/01-roles.sh
│   └── dev/postgresql.ssl.conf
├── backup/                   # xem 07
├── provision/                # xem 01
└── scripts/                  # deploy.sh, rollback.sh, pg-dev-user.sh, restore-*.sh
```

Trên VM: `/opt/apcs/deploy` = bản sync từ tag release, `/opt/apcs/env/*.env` = secret thật (chmod 600, chỉ ông giữ).

## `compose.yml` — service & giới hạn (VM 8 GB)

| Service | Image | Port host | mem_limit | Ghi chú |
|---|---|---|---|---|
| caddy | `caddy:2` | 80, 443 | 128m | volume `caddy_data`, `caddy_config` |
| fe | `ghcr.io/3h4524/apcs-fe:${FE_TAG}` | — | 512m | `extra_hosts: ["${APP_DOMAIN}:host-gateway"]` |
| api | `ghcr.io/3h4524/apcs-api:${API_TAG}` | — | 2g | env_file `api.env`; volumes `keyring:/data/keyring`, `models:/app/models`; healthcheck `curl -f localhost:8080/health`; **replicas 1** |
| media-worker | `ghcr.io/3h4524/apcs-media-worker:${API_TAG}` | — | 2500m, `shm_size: 1g`, cpus 1.5 | `APCS_API_URL=http://api:8080`, `AI_SCENE_CONCURRENCY=1` |
| redis | `redis:7-alpine` | — | 192m | `--appendonly yes --requirepass ${REDIS_PASSWORD} --maxmemory 128mb --maxmemory-policy noeviction` |
| postgres-prod | `pgvector/pgvector:pg18` | `127.0.0.1:2510:5432` | 1g | `shared_buffers=256MB`, `max_connections=100` |
| postgres-dev | `pgvector/pgvector:pg18` | `0.0.0.0:5432:5432` (tạm) | 768m | `ssl=on`, `shared_buffers=128MB`, `max_connections=80` |
| backup | build `deploy/backup` | — | 256m | xem `07` |

- Network `apcs`, subnet cố định `172.30.0.0/24`.
- `depends_on` với `condition: service_healthy` cho api → postgres-prod, redis.
- `restart: unless-stopped` cho tất cả.
- `logging: driver local, max-size 20m, max-file 5`.
- Tổng mem_limit ≈ 7.3 GB + swap 4 GB → còn đệm. Theo dõi `docker stats` tuần đầu, chỉnh lại.

## `Caddyfile` (bản nháp — phải `caddy validate` + test path ở mục Kiểm chứng)

```caddyfile
{
	email {$ACME_EMAIL}
}

{$APP_DOMAIN} {
	encode zstd gzip

	request_body {
		max_size 25MB
	}

	handle /internal/* {
		respond 404
	}

	@backend path /api/* /hubs/* /health
	handle @backend {
		reverse_proxy api:8080 {
			flush_interval -1
			transport http {
				read_timeout 10m
				write_timeout 10m
			}
		}
	}

	handle {
		reverse_proxy fe:3000
	}

	log {
		output stdout
		format filter {
			request>uri query {
				delete access_token
			}
		}
	}
}

www.{$APP_DOMAIN} {
	redir https://{$APP_DOMAIN}{uri} permanent
}
```

- `flush_interval -1`: SSE assistant không bị buffer. WebSocket SignalR được Caddy hỗ trợ sẵn.
- `read_timeout 10m`: AI-shot start ~4 phút, Gemini call dài.
- Lọc `access_token` khỏi log (SignalR fallback truyền token qua query).
- Header bảo mật (HSTS, `X-Content-Type-Options`, `Referrer-Policy`) thêm bằng `header` directive — **HSTS chỉ bật sau khi domain thật chạy ổn** (tránh khoá trình duyệt nếu cấu hình sai).

## `api.env` — khác biệt so với local

```
ASPNETCORE_ENVIRONMENT=Production
ASPNETCORE_FORWARDEDHEADERS_ENABLED=true
ConnectionStrings__DefaultConnection=Host=postgres-prod;Port=5432;Database=apcs;Username=apcs_app;Password=...;Maximum Pool Size=40
Redis__ConnectionString=redis:6379,password=...,abortConnect=false
App__BaseUrl=https://<domain>
Cors__AllowedOrigins=https://<domain>
ApiKeys__KeyRingPath=/data/keyring
MediaWorker__ApiKey=<random 48 chars>
RateLimiting__Enabled=true
```
+ toàn bộ key dịch vụ ngoài (Cloudinary, PayOS, SMTP, Google, Gemini, Assistant, MiniMax, Etsy, Translation) — **key prod riêng do ông giữ**.

## Script vận hành (`deploy/scripts/`)

- `deploy.sh <service...> <tag>`: ghi tag vào `/opt/apcs/deploy/.env`, lưu tag cũ vào `/opt/apcs/releases/<service>.prev`, `docker compose pull` + `up -d --no-deps <service>`, chờ healthy (timeout 180 s), fail → gọi `rollback.sh`.
- `rollback.sh <service>`: đọc `.prev`, `up -d` lại tag cũ.
- `pg-dev-user.sh add|remove <name>`: tạo/xoá login `dev_<name>` thuộc role `dev_rw` trên postgres-dev, in password 1 lần.

## Kiểm chứng (local trước, VM sau)

- [ ] Local: `docker compose -f deploy/compose.yml --env-file deploy/.env.local up -d` với `APP_DOMAIN=localhost` (Caddy cert nội bộ) → mọi service healthy.
- [ ] `curl -k https://localhost/internal/media-jobs/claim -X POST` → 404.
- [ ] `curl -k https://localhost/health` → 200; `/` → HTML FE.
- [ ] SSE `/api/assistant/chat` nhận token từng phần (không dồn cuối).
- [ ] SignalR `/hubs/notification` kết nối WebSocket (DevTools → Network → WS 101).
- [ ] Upload file 20 MB OK; 30 MB → 413.
- [ ] `docker stats` không service nào chạm mem_limit khi chạy 1 batch + 1 render video.
