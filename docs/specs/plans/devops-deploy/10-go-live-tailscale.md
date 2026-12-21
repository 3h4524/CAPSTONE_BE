# 10 — Go-live hardening (khi có dữ liệu thật)

> Ghi chú bắt buộc (ông yêu cầu 2026-11-07): **sau go-live, mọi truy cập DB phải qua Tailscale.**
> Prod DB → chỉ nhóm DevOps. Dev DB → chỉ nhóm dev. Ông thuộc cả 2.

## Tailscale

1. 👤 Tạo 2 group trong tailnet: `group:devops`, `group:dev`. Tag `tag:apcs-vm`, `tag:ci`.
2. 🤖 Cài Tailscale trên VM (`tailscale up --advertise-tags=tag:apcs-vm --ssh=false`).
3. ACL (bản nháp, ông dán vào admin console):
   ```json
   {
     "groups": {
       "group:devops": ["<email-ông>"],
       "group:dev": ["<email-ông>", "<email-dev-1>", "<email-dev-2>"]
     },
     "tagOwners": {
       "tag:apcs-vm": ["group:devops"],
       "tag:ci": ["group:devops"]
     },
     "acls": [
       { "action": "accept", "src": ["group:devops"], "dst": ["tag:apcs-vm:22,2510,5432"] },
       { "action": "accept", "src": ["group:dev"], "dst": ["tag:apcs-vm:5432"] },
       { "action": "accept", "src": ["tag:ci"], "dst": ["tag:apcs-vm:22"] }
     ]
   }
   ```
4. Compose: `postgres-dev` đổi port thành `${TAILSCALE_IP}:5432:5432`; `postgres-prod` đổi thành `${TAILSCALE_IP}:2510:5432` (giữ thêm `127.0.0.1:2510`).
5. GitHub Actions: thêm bước `tailscale/github-action` (OAuth client, tag `tag:ci`) trước SSH trong W1/W2/W3; `*_SSH_HOST` = tên MagicDNS của VM.
6. NSG: **xoá rule 5432 và 22 public**. Chỉ còn 80/443.
7. Báo dev cài Tailscale, đổi host dev DB sang tên MagicDNS.

## Checklist go-live khác

- [ ] Đổi toàn bộ password DB/Redis/`Jwt__SigningKey` đã từng dùng lúc thử nghiệm (JWT đổi = mọi người đăng nhập lại).
- [ ] PayOS chuyển key test → live; kiểm tra `PayOS__UsdToVndRate`.
- [ ] Bật HSTS trong Caddyfile.
- [ ] Xem lại ngưỡng rate limit theo log 429 thực tế.
- [ ] Xác nhận backup 7 ngày liên tục + 1 lần restore-test pass.
- [ ] Xoá/khóa project Neon (sau khi ông xác nhận không còn cần).
- [ ] Bản ghi DNS `db-dev.<domain>` (nếu đã tạo) → xoá, dùng MagicDNS.

## Kiểm chứng

- [ ] Từ máy ngoài tailnet: `nc -zv <ip> 5432` và `22` → fail.
- [ ] Dev (group:dev) nối dev DB OK, nối `:2510` → fail.
- [ ] Ông (devops) nối cả 2 OK.
- [ ] W1/W2 chạy xanh qua Tailscale.
