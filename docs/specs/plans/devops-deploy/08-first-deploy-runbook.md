# 08 — Runbook deploy lần đầu

Điều kiện: phase 1–6 xong, PR BE/FE đã merge vào nhánh tích hợp, đã tạo nhánh `production`, VM bootstrap xong.

## A. Chuẩn bị (👤)

1. Mua domain. Tại DNS provider: `A @ → <IP tĩnh VM>`, `A www → <IP>`, TTL 300.
2. Điền `/opt/apcs/env/*.env` theo `deploy/env/*.example` (key prod riêng). Sinh secret ngẫu nhiên: `openssl rand -base64 48` cho `Jwt__SigningKey`, `MediaWorker__ApiKey`, password DB/Redis.
3. Google Cloud Console → OAuth client → Authorized JavaScript origins thêm `https://<domain>`.
4. Cloudinary: dùng account/folder prod riêng (`Cloudinary__Folder=apcs-prod`).

## B. Lên hạ tầng (🤖 qua SSH, ông xem)

1. `docker compose up -d postgres-prod postgres-dev redis` → healthy.
2. Dev DB: restore dump + baseline (`05` §5). Tạo user cho từng dev (`pg-dev-user.sh add <tên>`), gửi riêng từng người.
3. Prod DB: `flyway migrate` + seed catalog (`05` §6).
4. `git tag v1.0.0` trên `production` của **BE** → W2 chạy → ông approve.
5. Tương tự **FE** `v1.0.0` → W3.
6. `docker compose up -d caddy backup` → Caddy xin cert (xem log `docker compose logs caddy`).
7. Ông đăng ký admin thật → gán role (`05` §6.4).
8. PayOS dashboard: webhook URL `https://<domain>/api/subscriptions/webhooks/payos`.

## C. Smoke test (👤 + 🤖, tick hết mới coi là xong)

- [ ] `https://<domain>` có ổ khoá hợp lệ; `http://` và `www.` redirect đúng.
- [ ] Đăng ký seller → nhận email verify (link trỏ đúng domain) → login email/password + Google.
- [ ] F5 trang private vẫn đăng nhập; vào `/` khi đã login bị redirect (SSR thấy cookie).
- [ ] Admin login + OTP email.
- [ ] Thêm API key → recreate container `api` → key vẫn dùng được.
- [ ] Tạo batch → upload CSV → chạy design generation → ảnh Cloudinary hiển thị.
- [ ] Render 1 video (media-worker) → xem được.
- [ ] Notification real-time (SignalR) + assistant chat stream.
- [ ] Mua gói test PayOS → webhook cập nhật subscription.
- [ ] `curl https://<domain>/internal/media-jobs/claim -X POST` → 404.
- [ ] Login sai 11 lần → 429 có thông báo.
- [ ] Đêm đầu: backup 02:00 chạy, Discord báo ✅.
- [ ] Dev: 1 bạn nối dev DB bằng `dev_<tên>` + SSL, chạy BE local OK.

## D. Sau deploy

- Cập nhật `AGENTS.md` workspace + BE: bỏ "Neon dùng chung", thêm dev DB mới + quy trình migration.
- Báo team: connection string dev, quy tắc migration, Neon chuyển read-only/xoá sau 1 tuần ổn định (👤 ông quyết).
- Team sửa Report 2 §6.2/6.3 + Figure 3 cho khớp hạ tầng thật.
