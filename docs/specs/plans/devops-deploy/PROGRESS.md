# Progress

| Phase | Trạng thái | Ghi chú |
|---|---|---|
| 0. Cloud | ✅ GCP `apcs-prod` (Free Trial), config gcloud `apcs` | account `de180430nguyensinhnhat@gmail.com` |
| 1. BE code | ✅ PR #65 | rate limit đã merge riêng #66 |
| 2. FE code | ✅ PR #82 | |
| 3. Compose + Caddy + backup | ✅ chạy trên VM | cert LE cho `136.85.0.214.sslip.io` OK |
| 4. Resource GCP + VM | ✅ 2026-11-08 | IP `136.85.0.214`, WIF, 3 SA, AR, Secret Manager, firewall IAP |
| 5. DB dev + prod | ✅ | dev: dump + baseline + V2, 5 user `dev_*` (creds trong secret `apcs-dev-db-users`); prod: V1+V2 + RAG |
| 6. CI/CD | 🟡 | `DEV_MIGRATION_BRANCH=merge-version-sc4`; chờ merge + tag v1.0.0 |
| 7. First deploy | ⬜ | |
| 8. Domain thật | ⬜ | ông mua → đổi `APP_DOMAIN` + `fe.build.env` |
| 9. Go-live Tailscale | ⬜ | |

## Ông cần làm
- Điền key ngoài vào `apcs-prod-secrets` (20 key đang rỗng).
- Mời `nhatnguyendev251@gmail.com` làm Owner qua Console (API bị chặn: ORG_MUST_INVITE_EXTERNAL_OWNERS).
