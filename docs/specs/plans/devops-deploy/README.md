# Plan DevOps — Deploy APCS lên Azure VM (Docker) + domain

> Trạng thái: **DRAFT — chờ duyệt**. Chưa code dòng nào.
> Ngày lập: 2026-11-07. Code base: FE `merge-version-mc4` (`db77067`), BE `merge-version-sc4` (`588a096`).
> Hạn cứng: hệ thống phải chạy ổn tới **13/12/2026** (bảo vệ). Mục tiêu prod lên được trước **~16/11** để kịp UAT Sprint 5–7.

## Mục tiêu

1. Toàn bộ app (FE + API + media-worker) chạy trên **1 VM Azure** bằng Docker Compose, sau **1 domain** có HTTPS.
2. **2 Postgres riêng** trên cùng VM: `postgres-prod` (cổng host `127.0.0.1:2510`) và `postgres-dev` (cổng `5432`, DB dùng chung cho team dev). Bỏ Neon.
3. Schema chỉ đổi qua **migration Flyway**; dev DB migrate tự động trên nhánh tích hợp do ông chỉ định; prod migrate tự động khi deploy.
4. **Backup tự động mỗi ngày** (trick: cron `pg_dump`, không có tính năng sẵn cho Postgres tự host).
5. **Rate limit toàn app** cho BE.
6. CD: prod chỉ deploy khi merge vào `production` **và** tạo tag.

## Ngoài phạm vi

- Môi trường app dev (không có — dev chạy FE/BE local với key riêng, chỉ dùng chung dev DB).
- Kubernetes/GKE, Azure App Service, Vercel (tài liệu ghi vậy nhưng hướng đã chốt là VM + Docker — xem `DECISIONS.md` D1).
- GPU video-quality-worker, OCR subprocess, admin "Run tests" (để tắt trên prod).

## Kiến trúc đích

```
Internet ── DNS A @, www ──▶ Azure VM (Ubuntu 24.04, 2 vCPU / 8 GB, IP tĩnh)
                              NSG: 22 (IP ông) · 80 · 443 · 5432 (tạm, tới go-live)
┌──────────────────────────── docker network apcs (172.30.0.0/24) ───────────────────────────┐
│ caddy :80/:443 ── /api/* /hubs/* /health ─▶ api:8080 ◀── media-worker (HTTP /internal/*)   │
│        └──────── /* ──────────────────────▶ fe:3000                                        │
│        └──────── /internal/* ─▶ 404                                                        │
│ api ─▶ postgres-prod:5432 (host 127.0.0.1:2510) · redis:6379 (AOF + password)              │
│ postgres-dev:5432 (host 0.0.0.0:5432, SSL) ◀── máy dev (tạm public, go-live → Tailscale)   │
│ backup (cron 02:00) ─▶ pg_dump prod + dev, key ring, redis ─▶ Azure Blob + Google Drive    │
└────────────────────────────────────────────────────────────────────────────────────────────┘
Media: Cloudinary (giữ nguyên). Outbound: Gemini, MiniMax, Ideogram, Etsy, PayOS, SMTP, HuggingFace.
```

## Thứ tự thực hiện

| Phase | File | Ai làm | Phụ thuộc |
|---|---|---|---|
| 0. Chốt subscription, quota, region | `01-azure-and-vm.md` §0 | 👤 ông | — |
| 1. Sửa code BE (Docker, proxy, rate limit, Flyway) | `02-backend-changes.md`, `05-database-flyway.md` §1–3 | 🤖 Claude | — (làm song song phase 0) |
| 2. Sửa code FE (Docker, site URL, images) | `03-frontend-changes.md` | 🤖 Claude | — |
| 3. Compose + Caddy + backup image | `04-compose-and-caddy.md`, `07-backup-restore.md` | 🤖 Claude | 1, 2 |
| 4. Dựng VM + bootstrap | `01-azure-and-vm.md` §1–4 | 👤 tạo resource, 🤖 script | 0 |
| 5. Dump Neon → baseline → restore dev, init prod | `05-database-flyway.md` §4–6 | 👤 dump, 🤖 restore | 3, 4 |
| 6. CI/CD | `06-cicd.md` | 🤖 + 👤 secrets | 1–5 |
| 7. First deploy + DNS + smoke test | `08-first-deploy-runbook.md` | 👤 DNS, 🤖 deploy | 6, domain đã mua |
| 8. Chuyển subscription free → Students | `09-subscription-migration.md` | 👤 + 🤖 | trước ngày 25 của free account |
| 9. Go-live hardening (Tailscale) | `10-go-live-tailscale.md` | 👤 + 🤖 | khi có dữ liệu thật |

Ký hiệu: 👤 = cần tài khoản/quyết định của ông · 🤖 = Claude làm (code, script, PR).

## Nhánh & PR

- BE: `chore/devops-deploy` tách từ `merge-version-sc4` → PR vào nhánh tích hợp mới nhất lúc đó.
- FE: `chore/devops-deploy` tách từ `merge-version-mc4` → PR tương tự.
- Có thể tách PR nhỏ hơn nếu review khó: (a) Docker + proxy, (b) rate limit, (c) Flyway, (d) CD.
- Nhánh `production` tạo mới từ nhánh tích hợp sau khi các PR trên được merge (`main` hiện quá cũ: FE 16/09, BE 26/08).

## File trong plan

- `DECISIONS.md` — mọi quyết định đã chốt + lý do.
- `01-azure-and-vm.md` — subscription, quota, VM, NSG, bootstrap.
- `02-backend-changes.md` — Dockerfile API, forwarded headers, rate limit, key ring, model ONNX.
- `03-frontend-changes.md` — Dockerfile FE, `NEXT_PUBLIC_SITE_URL`, `remotePatterns`.
- `04-compose-and-caddy.md` — compose, Caddyfile, env files, giới hạn tài nguyên.
- `05-database-flyway.md` — 2 Postgres, role, Flyway, baseline từ dump Neon, seed prod.
- `06-cicd.md` — workflow migrate dev, deploy prod theo tag, secrets.
- `07-backup-restore.md` — backup hằng ngày, retention, restore test.
- `08-first-deploy-runbook.md` — lần deploy đầu, DNS, smoke test.
- `09-subscription-migration.md` — chuyển free account → Students không downtime dài.
- `10-go-live-tailscale.md` — checklist go-live, Tailscale 2 nhóm.
- `11-risks.md` — rủi ro & việc còn mở.
- `PROGRESS.md` — tick tiến độ.
