# 02 — Thay đổi code BE (`CAPSTONE_BE`, nhánh `chore/devops-deploy`)

Tuân thủ `CAPSTONE_BE/AGENTS.md` + `CONTRIBUTING.md`: không comment thừa, mirror pattern có sẵn, chạy `dotnet test Capstone.sln` trước PR.

## B1. Dockerfile cho API — `API/Dockerfile` + `.dockerignore` ở root

- Multi-stage: `mcr.microsoft.com/dotnet/sdk:8.0` (restore theo `global.json`, `dotnet publish API/API.csproj -c Release -o /out /p:UseAppHost=false`) → `mcr.microsoft.com/dotnet/aspnet:8.0` (Debian bookworm, có sẵn ICU, **không** dùng alpine/invariant vì `vi-VN` trong `QuestPdfInvoiceRenderer.cs:88`).
- Runtime cài thêm `fontconfig` + `fonts-dejavu-core` (QuestPDF/SkiaSharp cần font), `curl` (healthcheck).
- `USER app` (user có sẵn trong image .NET 8), `WORKDIR /app`, `EXPOSE 8080`, `ENV ASPNETCORE_HTTP_PORTS=8080`.
- Thư mục `/app/models` và `/data/keyring` tạo sẵn, owner `app` (sẽ mount volume).
- Copy `.csproj` + `Directory.*.props` + `global.json` trước để cache layer restore.
- `.dockerignore` root: `**/bin`, `**/obj`, `.git`, `.env*`, `models/`, `artifacts/`, `tests/**/TestResults`, `**/node_modules`, `media-worker/node_modules`, `video-quality-worker/`, `*.dump`.
- Kiểm chứng: `docker build -f API/Dockerfile -t apcs-api:local .` < 5 phút, image < 400 MB.

## B2. media-worker image

- Giữ `media-worker/Dockerfile` (context = repo root). `.dockerignore` root ở B1 đã chặn file nặng.
- Thêm `HEALTHCHECK`? — worker không có HTTP; bỏ qua, dùng `restart: unless-stopped`.

## B3. Reverse proxy / forwarded headers

- Không sửa code: set `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` trong `api.env` (host tự thêm middleware ở đầu pipeline, tin `X-Forwarded-For`/`Proto`).
- An toàn vì API chỉ nghe trong mạng Docker, Caddy ghi đè `X-Forwarded-For` của client.
- `UseHttpsRedirection` (`Program.cs:169`) giữ nguyên: sau khi có forwarded proto = https thì không redirect loop. **Không** set `ASPNETCORE_HTTPS_PORT`.
- Kiểm chứng: gọi `/api/auth/login` qua domain → bảng token/audit ghi đúng IP máy ông, không phải `172.30.x.x`.

## B4. Rate limit toàn app

Tạo `API/Extensions/ApiRateLimiting.cs` theo pattern `AssistantRateLimiting.cs`; options `Infrastructure/Options/RateLimitingOptions.cs` (hoặc `API/Options` nếu chỉ API dùng) bind section `RateLimiting`, có `ValidateOnStart` như các options khác.

| Policy | Áp vào | Partition | Mặc định |
|---|---|---|---|
| **Global limiter** | mọi request trừ danh sách miễn | user id (claim `NameIdentifier`/`sub`) nếu đã login, ngược lại IP | user: 600 req/phút · IP ẩn danh: 300 req/phút (fixed window, queue 0) |
| `auth` | `register`, `login`, `google`, `verify-email`, `resend-verification`, `forgot-password`, `reset-password` (không gồm `refresh`) | IP | 20 req/phút |
| `auth-otp` | `admin/verify-2fa`, `admin/resend-otp` | IP | 5 req/phút |
| `assistant-chat` (có sẵn) | giữ nguyên | — | 20/phút |

- **Miễn** (dùng `RateLimitPartition.GetNoLimiter`): `/health`, `/internal/*` (media-worker), `/hubs/*` (SignalR long-lived), `/api/subscriptions/webhooks/payos`.
- `OnRejected`: status 429, header `Retry-After`, body `ApiResponse<object>.Failure([...], "Too many requests. Try again in N seconds.")` để FE hiển thị toast như lỗi khác.
- `RateLimiting:Enabled` (mặc định `true`); `tests/APCS.IntegrationTests/TestSupport/ApiFactory.cs` set `false` để test/E2E không bị 429; thêm test riêng bật limiter với limit nhỏ.
- Gắn policy bằng `[EnableRateLimiting(ApiRateLimiting.AuthPolicy)]` trên từng action trong `AuthController.cs` (routes ở dòng 27–291).
- Middleware order trong `Program.cs`: giữ `UseRateLimiter()` sau `UseAuthentication()` để có user id.
- Phụ thuộc B3 (không có forwarded headers → mọi người chung 1 IP proxy).
- Test:
  - Unit (`tests/APCS.Api.UnitTests/Extensions/ApiRateLimitingTests.cs`): chọn partition đúng (user vs IP), path miễn trả no-limiter.
  - Integration (`tests/APCS.IntegrationTests/RateLimiting/…`): login sai 11 lần → lần 11 = 429 + `Retry-After`; `/health` 200 lần không bị chặn.

## B5. Data Protection key ring

- Không sửa code (`Infrastructure/DependencyInjection.cs:272-274` đã hỗ trợ). Set `ApiKeys__KeyRingPath=/data/keyring`, mount volume `keyring`, đưa vào backup (`07`).
- Kiểm chứng: lưu 1 API key seller → `docker compose up -d --force-recreate api` → key vẫn hiển thị/test được.

## B6. Model ONNX

- Mount volume `models` vào `/app/models`; lần đầu `SegmentationModelInstaller` tự tải (~210 MB, có sha256).
- Kiểm chứng: log "Segmentation model installed." lần đầu; restart lần 2 không tải lại.

## B7. Tính năng không chạy trong container (để tắt)

- `DesignTextCheck:Enabled=false`, `VideoQuality:Enabled=false` (mặc định đã tắt — chỉ cần không bật).
- Admin TestReports "Run" cần dotnet SDK + `../CAPSTONE_FE` → ghi rõ trong `docs/DEPLOYMENT.md` là không hỗ trợ trên prod (không sửa code).

## B8. Tài liệu & cấu hình mẫu

- `deploy/env/api.env.example`: **toàn bộ** key ở mục 9 báo cáo audit (chỉ tên + giá trị giả), nhóm theo section.
- `docs/DEPLOYMENT.md`: kiến trúc, cách deploy, rollback, restore — trỏ tới `deploy/`.
- Cập nhật `CONTRIBUTING.md` §"Database-first schema workflow" và `AGENTS.md`: bỏ Neon, quy trình migration Flyway (xem `05`).

## Kiểm chứng tổng BE

- [ ] `dotnet build Capstone.sln -c Release` + `dotnet test Capstone.sln` xanh.
- [ ] `docker compose -f deploy/compose.yml up` (local, xem `04`) → `/health` 200, login, SignalR, SSE assistant chạy qua Caddy.
- [ ] 429 trả đúng envelope `ApiResponse`.

> Đã chỉnh ngưỡng lên 600/300/20/5 khi làm: UAT ở trường dùng chung 1 IP NAT nên 10/phút cho auth dễ khoá cả lớp.
