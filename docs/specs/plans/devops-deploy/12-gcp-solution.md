# 12 — Giải pháp chốt: Google Cloud + GitHub Actions + Secret Manager

> Trạng thái: **CHỜ DUYỆT** (2026-11-08). Thay cho phần Azure/GHCR/GitHub-secrets trong 01, 04, 06.
> Đã verify: quyền GitHub (`nhat251` = write trên `3h4524/CAPSTONE_BE|FE`, public, không ruleset),
> quyền GCP (`de180430nguyensinhnhat@gmail.com` = owner `apcs-prod`, chủ org `767659593797`),
> org policy, API, pipeline uctalent (`uc-smile-backend`, `uc-talent-backend`).

## 1. Tổng quan

```
GitHub (3h4524/CAPSTONE_BE|FE, public)
  push tag v* trên production ──► GitHub Actions ──WIF (không key)──► GCP apcs-prod
                                     │ build image ──► Artifact Registry (asia-southeast1/apcs)
                                     │ gcloud compute ssh/scp --tunnel-through-iap
                                     ▼
VM vm-apcs-prod (e2-standard-2, Ubuntu 24.04, asia-southeast1-b, IP tĩnh)
  ├─ render-env.sh: đọc Secret Manager bằng SA của VM ──► /opt/apcs/env/*.env (600)
  ├─ docker compose: caddy · fe · api · media-worker · redis · postgres-prod · postgres-dev · backup
  └─ backup 02:00 ──► gs://apcs-backups-64e51c (SA của VM) + Google Drive
```

## 2. Định danh & quyền

| Ai | Định danh | Quyền | Dùng khi |
|---|---|---|---|
| Ông | `de180430nguyensinhnhat@gmail.com` | owner project, chủ org | quản trị, nhập secret, SSH qua IAP |
| Ông (account chính, tuỳ chọn) | `nhatnguyendev251@gmail.com` | `roles/owner` trên `apcs-prod` | để làm việc bằng 1 account; cấu hình gcloud `apcs` vẫn tách khỏi `uctalent-dev` |
| VM | SA `apcs-vm` | `secretmanager.secretAccessor` (chỉ secret `apcs-prod-*`, `apcs-dev-*`), `artifactregistry.reader` (repo `apcs`), `storage.objectAdmin` (bucket backup), `logging.logWriter` | đọc secret, pull image, ghi backup |
| CI deploy | SA `apcs-deployer` qua WIF | `artifactregistry.writer` (repo `apcs`), `iap.tunnelResourceAccessor`, `compute.osAdminLogin` + `compute.viewer` (chỉ VM), `iam.serviceAccountUser` trên `apcs-vm` | push **tag** trên 2 repo |
| CI migrate dev | SA `apcs-dev-migrator` qua WIF | `iap.tunnelResourceAccessor`, `secretAccessor` chỉ secret `apcs-dev-migrator-password` | push **nhánh** = `DEV_MIGRATION_BRANCH` trên repo BE; **không SSH được** |

WIF: pool `github`, provider `github-actions` (issuer `https://token.actions.githubusercontent.com`)
- Điều kiện provider: `assertion.repository in ['3h4524/CAPSTONE_BE','3h4524/CAPSTONE_FE'] && assertion.event_name in ['push','workflow_dispatch']` → PR (kể cả từ fork) không lấy được token.
- Mapping `attribute.repo_ref = assertion.repository + '@' + assertion.ref_type`:
  - `apcs-deployer` ← `.../attribute.repo_ref/3h4524/CAPSTONE_BE@tag` và `.../3h4524/CAPSTONE_FE@tag`
  - `apcs-dev-migrator` ← `.../attribute.repo_ref/3h4524/CAPSTONE_BE@branch`
- Workflow còn tự kiểm commit của tag nằm trên `production` trước khi deploy.

Org policy: **không đổi**. `iam.disableServiceAccountKeyCreation` đang bật — giải pháp không dùng file key nào (khác uctalent dùng `sa.json`).

## 3. Mạng

| Rule | Nguồn | Cổng | Ghi chú |
|---|---|---|---|
| xoá `default-allow-ssh`, `default-allow-rdp` | — | 22, 3389 | đang mở `0.0.0.0/0` cho mọi VM |
| `apcs-allow-web` | `0.0.0.0/0` | 80, 443 | Caddy |
| `apcs-allow-iap` | `35.235.240.0/20` (IAP) | 22, 5432 | SSH người + CI, tunnel migrate dev |
| `apcs-allow-dev-postgres` | `0.0.0.0/0` | 5432 | **tạm**, go-live → xoá, dùng Tailscale |
- VM bật OS Login (`enable-oslogin=TRUE`); không có SSH key trong metadata; người vào bằng `gcloud compute ssh vm-apcs-prod --tunnel-through-iap --configuration=apcs` (IP nhà đổi không sao).
- Postgres prod chỉ bind `127.0.0.1:2510` (vào bằng tunnel SSH).

## 4. Secret & cấu hình

Nguyên tắc (giống uctalent): **giá trị không bí mật nằm trong file commit, bí mật nằm trong Secret Manager**.

| Nơi | Nội dung |
|---|---|
| `deploy/env/*.env.tpl` (commit, repo BE) | toàn bộ biến của từng service; giá trị thường viết thẳng (domain, CORS, rate limit, Cloudinary folder, PayOS rate, model AI…), bí mật để dạng `${TEN_BIEN}` |
| Secret `apcs-prod-secrets` (JSON) | mật khẩu DB/Redis, `Jwt__SigningKey`, `MediaWorker__ApiKey`, key Cloudinary/PayOS/SMTP/Gemini/Assistant/MiniMax/Etsy/Translation, Google Client ID, token Google Drive, Discord webhook |
| Secret `apcs-dev-secrets` (JSON) | mật khẩu superuser/backup của DB dev |
| Secret `apcs-dev-migrator-password` | mật khẩu `apcs_migrator` DB dev (tách riêng để CI dev chỉ đọc đúng cái này) |
| `deploy/fe.build.env` (commit, repo FE) | `NEXT_PUBLIC_API_BASE_URL`, `NEXT_PUBLIC_SITE_URL`, `NEXT_PUBLIC_GOOGLE_CLIENT_ID`, `GOOGLE_ANALYTICS_MEASUREMENT_ID` — đều là giá trị public |

- `render-env.sh` (trên VM, mỗi lần deploy): `gcloud secrets versions access latest` → `envsubst` vào từng `.tpl` → `/opt/apcs/env/*.env` (600); thiếu biến nào → dừng, không deploy.
- Mật khẩu nội bộ (DB, Redis, JWT, MediaWorker) **Claude sinh ngẫu nhiên và nạp thẳng** vào Secret Manager; ông chỉ điền key dịch vụ ngoài.
- Đổi secret = thêm version mới + chạy lại deploy (hoặc `render-env.sh` + restart).
- GitHub: **không có secret nào**. Chỉ 1 repo variable `DEV_MIGRATION_BRANCH` (ông tự set được với quyền write).

## 5. Image

Artifact Registry `asia-southeast1-docker.pkg.dev/apcs-prod/apcs/{apcs-api,apcs-media-worker,apcs-fe}`, tag = git tag + commit SHA; cleanup policy giữ 5 bản mới nhất mỗi image. VM pull bằng SA `apcs-vm` (`gcloud auth configure-docker`).

## 6. Luồng CI/CD

| Sự kiện | Workflow | Các bước |
|---|---|---|
| PR / push nhánh | `backend-ci.yml`, `ci.yml` (có sẵn) | lint, test, build, Flyway trên DB trống — **không deploy** |
| Push `DEV_MIGRATION_BRANCH` có đổi `migrations/` | `migrate-dev.yml` | WIF `apcs-dev-migrator` → đọc mật khẩu → `gcloud compute start-iap-tunnel vm-apcs-prod 5432` → `flyway migrate` DB dev |
| Push tag `v*` repo **BE** | `deploy-prod.yml` | guard tag ∈ `production` → test → WIF `apcs-deployer` → build+push `apcs-api`, `apcs-media-worker` → `gcloud compute scp` `deploy/` + `migrations/` (IAP) → `gcloud compute ssh` chạy `release.sh api <tag>`: render-env → backup prod → flyway migrate prod (trên VM) → pull + up → chờ healthy, không thì rollback image → prune image cũ → smoke `/health` |
| Push tag `v*` repo **FE** | `deploy-prod.yml` | guard → lint/typecheck/test → WIF → build (args từ `deploy/fe.build.env`) + push `apcs-fe` → `release.sh fe <tag>` → smoke `/` |
| Rollback | `workflow_dispatch` chọn **ref = tag cũ** | như trên nhưng bỏ build và migrate; hoặc `rollback.sh` trên VM |

**Không approve**: tag hợp lệ là tự deploy. Hệ quả: ai có quyền write trên repo và tag được trên `production` là deploy được prod.

## 7. Backup

Như `07-backup-restore.md`; remote đổi thành `gcs:apcs-backups-64e51c` (SA của VM, `env_auth`) + Google Drive. Pre-deploy backup nằm trong `release.sh`.

## 8. Thay đổi code (PR BE #65, FE #82)

- BE: `deploy/env/*.env.tpl`, `deploy/scripts/render-env.sh`, `deploy/scripts/release.sh`, `deploy/scripts/migrate.sh` (Flyway trên VM); compose đổi image sang Artifact Registry; `deploy-prod.yml`, `migrate-dev.yml` dùng WIF + IAP (bỏ `setup-ssh` action, bỏ environment/approve, bỏ GHCR); `create-gcp-resources.sh` thêm Artifact Registry, Secret Manager, WIF, 3 SA, firewall IAP, OS Login, xoá firewall mặc định; `bootstrap-vm.sh` cài `google-cloud-cli` nếu thiếu, cấu hình docker credential helper; docs cập nhật.
- FE: `deploy/fe.build.env`, `deploy-prod.yml` dùng WIF + Artifact Registry, bỏ `setup-ssh`.
- Kiểm chứng local trước khi chạy thật: lint YAML, `bash -n`, render-env với secret giả, smoke compose như lần trước.

## 9. Thứ tự thực hiện & ai làm

| # | Việc | Ai |
|---|---|---|
| 1 | Sửa code mục 8, test local, push vào 2 PR | Claude |
| 2 | Chạy `create-gcp-resources.sh` (cần ông "ok" vì tốn credit) | Claude |
| 3 | Sinh mật khẩu nội bộ → Secret Manager; tạo secret rỗng + danh sách key ngoài | Claude |
| 4 | Điền key dịch vụ ngoài vào `apcs-prod-secrets`; tạo webhook Discord; `rclone config` Google Drive | Ông |
| 5 | Bootstrap VM, dựng DB dev (restore dump + baseline), tạo user DB cho dev, gửi IP | Claude |
| 6 | Dựng DB prod (V1+V2 + RAG) | Claude |
| 7 | Merge #65, #82 vào nhánh tích hợp; tạo nhánh `production`; set `DEV_MIGRATION_BRANCH` | Ông duyệt, Claude làm |
| 8 | Tag `v1.0.0` BE rồi FE → deploy tự động → smoke test | Claude |

## 10. Chi phí (ước lượng, chưa tra bảng giá chính xác)

VM ~60 + đĩa ~7 + IP ~4 + Artifact Registry/Secret Manager ~2 ≈ **73 USD/tháng** → 90 ngày ≈ 220 / 300 USD credit. IAP, WIF, Actions (repo public) miễn phí.

## 11. Rủi ro còn lại

- Chưa có domain → chạy `<IP>.sslip.io`; Google OAuth có thể không nhận origin sslip.io (login email vẫn chạy).
- Ai có write + tag được là deploy prod (không approve) — đúng yêu cầu, cần kỷ luật tag.
- DB dev public tới go-live (đã chấp nhận).
