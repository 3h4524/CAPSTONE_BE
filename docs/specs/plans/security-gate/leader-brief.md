# Security CI/CD — Tóm tắt trình leader (1 trang)

> Mục tiêu: **chặn deploy khi có lỗ hổng** (fail → không deploy).
> Đã quét thật toàn bộ 2 repo (2026-11-09), chi tiết đầy đủ trong `plans/security-gate/report.md`.

## 1. Việc đã làm xong (không cần duyệt)

- **FE**: vá 4 critical RCE của `next@16.0.7` + `axios` + `sharp` + pin `ajv` — đã merge (PR #92).
- **BE**: pin `System.Security.Cryptography.Pkcs 8.0.2` (High CVE-2026-84008) — đã merge (PR #83).

## 2. Lỗ hổng không vá được ngay — xin leader duyệt accepted-risk

| Package | Mức | Lý do không vá | Điều kiện revisit |
|---|---|---|---|
| `SixLabors.ImageSharp 3.1.12` (BE) | 4 High + 2 Moderate | bản vá `>=3.2.0` bắt buộc SixLabors license key cho build Release (CI đỏ); đăng ký Community license (free, cần leader/team làm) | có license key |
| `zod` (FE, 1 High) | 1 High | bản vá `>=4.6.6` đổi behavior; fix schema ở PR follow-up | PR fix schema |
| `@remotion/*` + `zod` (media-worker) | 10 High + 6 Moderate | nâng version đổi behavior, ảnh hưởng render pipeline | review từng advisory |

Các mục này sẽ được ghi vào `security-acceptances.json` với `{id, reason, expires}` — quét tự bỏ qua, **hết hạn tự đỏ lại** buộc phải revisit.

## 3. Đề xuất pipeline (GitHub Actions, free, 0 infra)

```
PR ──► [security: audit + gitleaks + Trivy + CodeQL] ──► merge
              │
tag v* ──► [security gate] ──► deploy ──► smoke test
```

5 lớp quét, tất cả free cho repo public:
1. **Dependency**: `pnpm audit` / `dotnet list --vulnerable` / `npm audit`
2. **Secret**: gitleaks (đã quét thử: 7 findings, toàn false-positive)
3. **Docker image**: Trivy scan trước khi deploy
4. **SAST**: CodeQL (bật sẵn trong Settings, không cần code)
5. **Dependabot**: cập nhật dependency tự động

Ngưỡng khởi đầu: **fail chỉ ở critical**; high/moderate chỉ cảnh báo. Đã vá xong FE rồi nên gate không chặn hiện tại.

## 4. Vì sao KHÔNG dùng Jenkins + SonarQube

1. **Không bắt được lỗi thật**: production đang chạy 4 RCE critical của Next.js — `pnpm audit` (free) bắt được, SonarQube Community **không** quét dependency. Nếu tuần trước đã dựng Jenkins+SonarQube thì lỗi này vẫn lọt.
2. **Chi phí**: VM prod 8 GB đã hết RAM; Jenkins + SonarQube cần thêm ~4–6 GB → thuê VM mới hoặc làm sập prod.
3. **Rủi ro bảo mật**: Jenkins cần thêm endpoint public + buộc bỏ cơ chế đăng nhập GCP không-key (Workload Identity) đang dùng → tụt 1 bậc bảo mật.
4. **Nếu cần "Sonar" trong báo cáo đồ án → SonarCloud**: cùng hãng, cùng UI, free cho repo public, không cần server.

## 5. Những gì cần leader quyết

1. Duyệt combo GitHub Actions + free tools (mục 3) hay vẫn muốn Jenkins/SonarQube?
2. Duyệt danh sách accepted-risk ở mục 2 (3 nhóm).
3. Ngưỡng gate: critical trước, siết high sau.
4. Nhờ owner repo (3h4524) bật: ruleset branch `production` (require PR + required checks), Dependabot, secret scanning, CodeQL default setup.
