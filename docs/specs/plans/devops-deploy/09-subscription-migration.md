# 09 — Chuyển free account → Azure for Students

Bắt đầu **T0 + 22**, xong trước **T0 + 27** (T0 = ngày kích hoạt free account). Downtime dự kiến 15–30 phút (thời gian restore + DNS).

> ⚠️ Không bấm "Upgrade to pay-as-you-go" trên free account. Hết 30 ngày không nâng → resource bị tắt và xoá — đó là kết quả mong muốn sau khi đã chuyển xong.

## Chuẩn bị (T0 + 22)

1. 👤 Kích hoạt Azure for Students (nếu chưa), `az account set -s <students-sub>`, kiểm tra region/quota như `01` §0.
2. 👤 Hạ TTL bản ghi DNS xuống 60 s.
3. 🤖 Chạy `create-azure-resources.sh` trên subscription Students → VM mới + IP mới + Storage mới.
4. 🤖 `bootstrap-vm.sh` trên VM mới. Copy `/opt/apcs/env/*` (scp qua máy ông, không qua GitHub).
5. 🤖 Pull image cùng tag đang chạy, `up -d` postgres-prod/dev, redis (chưa bật caddy/api).

## Cắt chuyển (chọn giờ ít người dùng)

1. Thông báo team (Discord) dừng ghi vào dev DB.
2. VM cũ: `docker compose stop caddy api media-worker` → `backup.sh --label migrate` (dump prod + dev, key ring, redis).
3. Copy bộ backup sang VM mới (`scp` qua máy ông hoặc `rclone` từ Google Drive).
4. VM mới: `restore-db.sh prod`, `restore-db.sh dev`, `restore-keyring.sh`, copy `redis.rdb` vào volume redis.
5. Đổi DNS A → IP mới. `up -d` toàn bộ. Caddy xin cert mới.
6. Cập nhật GitHub secrets: `PROD_SSH_HOST`, `PROD_SSH_KNOWN_HOSTS`, `DEV_SSH_*`; `backup.env` trỏ Storage mới (SAS mới).
7. Chạy lại smoke test `08` §C (rút gọn: login, batch, video, webhook, backup).
8. Báo dev đổi host dev DB (nếu dùng IP; nên dùng tên `db-dev.<domain>` → chỉ đổi DNS).

## Dọn dẹp

- Giữ VM cũ **stopped (deallocated)** 2 ngày làm đường lùi, rồi xoá resource group cũ.
- Tăng TTL DNS lại 300–3600.
- Ghi vào `PROGRESS.md`: ngày chuyển, credit còn lại Students.
