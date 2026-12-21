# 07 — Backup hằng ngày & restore

> Kết luận báo ông: **không có tính năng backup sẵn** cho Postgres tự chạy trong container (chỉ Azure Database for PostgreSQL managed mới có). Azure VM Backup có nhưng chỉ crash-consistent (snapshot đĩa lúc DB đang ghi) và tốn thêm phí → dùng **trick cron `pg_dump`**.

## Image `deploy/backup/`

- `Dockerfile`: `FROM postgres:18-alpine` (pg_dump 18 khớp server) + `apk add rclone redis curl tzdata` + `supercronic` (cron chạy được trong container, log ra stdout).
- `crontab`: `0 2 * * * /usr/local/bin/backup.sh` (TZ `Asia/Ho_Chi_Minh`).
- Volume mount: `backups:/backups`, `keyring:/keyring:ro`.
- Env (`backup.env`): `PGPASSWORD_PROD`, `PGPASSWORD_DEV` (role `apcs_backup`), `REDIS_PASSWORD`, `RCLONE_CONFIG_AZ_*` (Azure Blob SAS chỉ cho container `apcs-backups`), `RCLONE_CONFIG_GDRIVE_*` (token Google Drive), `DISCORD_WEBHOOK_URL`.

## `backup.sh`

1. `pg_dump -Fc -h postgres-prod -U apcs_backup apcs > /backups/daily/prod-<date>.dump`
2. `pg_dump -Fc -h postgres-dev -U apcs_backup apcs > /backups/daily/dev-<date>.dump`
3. `tar czf /backups/daily/keyring-<date>.tgz -C /keyring .` (**bắt buộc** — mất key ring = API key seller không giải mã được)
4. `redis-cli -h redis -a $REDIS_PASSWORD --rdb /backups/daily/redis-<date>.rdb`
5. Chủ nhật: copy bộ trong ngày sang `/backups/weekly/`.
6. `pg_restore --list` từng file dump để chắc không hỏng; tính `sha256sum`.
7. `rclone copy /backups az:apcs-backups` và `rclone copy /backups gdrive:apcs-backups`.
8. Retention: local `find daily -mtime +7 -delete`, `weekly -mtime +28`; remote `rclone delete --min-age 8d az:apcs-backups/daily` (+ weekly 29d) cho cả 2 remote; Blob có thêm lifecycle 35 ngày làm lưới an toàn.
9. Gửi Discord: ✅ kích thước từng file / ❌ bước lỗi. `set -euo pipefail` + `trap` để lỗi luôn báo.
- Option `--only prod --label <x>`: dùng cho backup trước deploy (W2 bước 5), lưu vào `/backups/predeploy/`, giữ 10 bản gần nhất.

## Restore

- `deploy/scripts/restore-db.sh <prod|dev> <file.dump>`: dừng `api` + `media-worker` (nếu prod) → `pg_restore --clean --if-exists --no-owner -d apcs` bằng `apcs_migrator` → chạy lại GRANT (`05` §1) → start lại.
- `deploy/scripts/restore-keyring.sh <file.tgz>`: giải nén vào volume `keyring` → restart `api`.
- `deploy/scripts/restore-test.sh <file.dump>`: dựng container `pgvector/pgvector:pg18` tạm → restore → đếm bảng + `SELECT count(*)` vài bảng chính + `flyway info` → xoá container. **Chạy mỗi tuần** (cron Chủ nhật 03:00 trong cùng image, báo Discord).

## Setup (👤 ông)

1. Azure: tạo SAS cho container `apcs-backups` (quyền r/w/l/d, hết hạn 31/12/2026) → dán vào `backup.env`.
2. Google Drive: `rclone config` trên máy ông (remote kiểu `drive`, scope `drive.file`) → copy token vào `backup.env`.
3. Discord: tạo webhook trong kênh team → `DISCORD_WEBHOOK_URL`.

## Kiểm chứng

- [ ] `docker compose run --rm backup /usr/local/bin/backup.sh` → 4 file trong `daily/`, có trên Blob + Drive, Discord báo ✅.
- [ ] `restore-test.sh` với dump prod vừa tạo → pass.
- [ ] Diễn tập thật 1 lần: restore dump dev vào dev DB đang chạy → app local của dev vẫn chạy.
- [ ] Sau 2 đêm: có 2 bộ backup tự động, đúng giờ 02:00.
