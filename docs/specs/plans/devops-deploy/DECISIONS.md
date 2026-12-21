# Decisions

| # | Quyết định | Lý do / nguồn |
|---|---|---|
| D1 | Self-host trên **1 Azure VM + Docker Compose**, FE cũng chạy trên VM | Ông chốt 2026-11-07. Lệch với Report 2 (Vercel + App Service) và sơ đồ nhánh (GKE) → team cần sửa Report 2 §6.2/6.3 + Figure 3 |
| D2 | **1 hostname**, định tuyến theo path: `/api/*`, `/hubs/*`, `/health` → API; còn lại → FE; `/internal/*` → 404 | Cookie `__Host-apcs_access` không thể có `Domain` → FE SSR (`src/api/session.ts`) chỉ thấy cookie nếu cùng host. Cùng origin luôn nên CORS/SignalR/SSE đơn giản |
| D3 | **Không có môi trường app dev**; chỉ **dev DB** dùng chung | Ông chốt. Dev chạy FE/BE local với key riêng |
| D4 | **2 container Postgres riêng**: dev host port `5432`, prod `2510` (bind `127.0.0.1`) | Ông chốt. Tách hoàn toàn password/volume/tài nguyên; prod không cần lộ ra internet vì API đi qua mạng Docker |
| D5 | Dev DB tạm **mở public** (có SSL + user riêng từng dev); **go-live bắt buộc Tailscale**: prod chỉ nhóm DevOps, dev chỉ nhóm dev, ông ở cả 2 | Ông chốt — chưa có dữ liệu quan trọng |
| D6 | **Flyway** quản lý schema, file SQL `migrations/V<yyyyMMddHHmm>__<desc>.sql`, `outOfOrder=true` | Ông chốt Flyway. Timestamp tránh trùng version giữa các dev; outOfOrder vì nhánh merge không theo thứ tự |
| D7 | Baseline = schema-only từ dump Neon của ông → `V1__baseline.sql`; dev restore full dump rồi `flyway baseline`; prod dựng từ `V1` + seed catalog | Repo không còn DDL đầy đủ (bị xoá ở `ef3b8c3`); 27 file `scripts/sql` coi như đã nằm trong baseline |
| D8 | Dev DB migrate tự động khi push lên nhánh = biến repo **`DEV_MIGRATION_BRANCH`** (ông set tay, không regex) | Ông chốt. GitHub không cho dùng biến trong `on.push.branches` → filter bằng `if:` ở job |
| D9 | Prod deploy: tag `v*` **và** commit của tag phải nằm trên `production`; GitHub Environment `production` có required reviewer = ông | Ông chốt "merge vào production rồi tạo tag" |
| D10 | Dev user DB **chỉ có quyền DML**; chỉ role `apcs_migrator` (CI) được DDL | Ép "dev chỉ đổi DB bằng file migration" |
| D11 | Backup = **cron `pg_dump -Fc` 02:00 (Asia/Ho_Chi_Minh)** cho cả 2 DB + key ring + Redis → **Azure Blob + Google Drive**; giữ 7 daily + 4 weekly | Postgres tự host không có backup sẵn (chỉ Azure Database for PostgreSQL managed mới có). Azure VM Backup chỉ crash-consistent. Bản ngoài Azure vì hết credit = mất Blob |
| D12 | Subscription: **Azure free account (200 USD/30 ngày)** chạy trước → **chuyển sang Students (100 USD/12 tháng)** trước ngày 25 | Mục tiêu "đủ thời gian tới 13/12". Không bao giờ bấm nâng pay-as-you-go. Fallback: không có thẻ → Students từ đầu |
| D13 | VM `Standard_B2as_v2` hoặc `B2ms` (2 vCPU / 8 GB) + swap 4 GB, OS disk P6 64 GB | Vừa túi Students (~55–75 USD/tháng, ước lượng); P6 nằm trong free 12 tháng |
| D14 | Rate limit toàn app bằng `Microsoft.AspNetCore.RateLimiting` có sẵn (không thêm package) | Mở rộng pattern `AssistantRateLimiting` đã có |
| D15 | Forwarded headers qua `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` + Caddy (Caddy không tin `X-Forwarded-For` từ client) | API không lộ ra ngoài, chỉ Caddy gọi vào → zero code, an toàn |
| D16 | Model ONNX để trên **volume `models`** (tải 1 lần lúc khởi động đầu) | Không phình image 210 MB; installer có sẵn sha256 check |
| D17 | Hạ tầng (compose, Caddyfile, backup, script) nằm trong **`CAPSTONE_BE/deploy/`** | BE sở hữu DB + migration; FE workflow chỉ đụng service `fe` |
| D18 | Image registry: **GHCR** (`ghcr.io/3h4524/apcs-api|apcs-fe|apcs-media-worker`) | Miễn phí với GitHub, cùng chỗ với repo |
| D19 | `ASPNETCORE_ENVIRONMENT=Production` trên VM | `Development` bật Swagger, `/api/dev/*` anonymous, ghim CORS localhost |
| D20 | Migration **forward-only**; rollback app = đổi tag image, DB không rollback; migration phải backward-compatible (expand → contract) | Đơn giản, an toàn với 1 instance |
| D21 | **Chuyển sang Google Cloud** (Free Trial 300 USD / 90 ngày, `e2-standard-2`, `asia-southeast1`), bỏ kế hoạch Azure free→Students | Ông chốt 2026-11-08; 90 ngày phủ trọn tới 13/12. Script `deploy/provision/create-gcp-resources.sh`; Azure script giữ làm dự phòng |
| D22 | Chưa mua domain: chạy bằng **`<ip>.sslip.io`** (vẫn có HTTPS Let's Encrypt); DB dev nối bằng IP | Cookie `__Host-` cần HTTPS nên không chạy `http://<ip>` được |
| D23 | Baseline = schema Neon 29/10 + mọi delta `scripts/sql` sau đó (hướng C, Neon hết quota); khớp EF model từng cột; giữ 129 CHECK + index biểu thức. `V2__seed_catalog.sql` idempotent cho catalog | Ông chọn C 2026-11-08 |
| D24 | Dev DB khởi tạo từ `~/fpt/.local-db/apcs-dev-seed-20261108.dump` (data 29/10 + schema mới) rồi `flyway baseline`; prod = V1 + V2 + `apcs-prod-rag-20261108.dump` (kho RAG listing) | FAQ assistant (14 doc ingest 31/10) không có trong dump → ingest lại qua admin RAG |
