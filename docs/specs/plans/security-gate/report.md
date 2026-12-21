# Report: Security gate trước deploy cho CAPSTONE_FE / CAPSTONE_BE

> Đối tượng đọc: AI reviewer (opencode / Claude) hoặc con người. Báo cáo tổng hợp pipeline hiện tại,
> baseline quét thật, đánh giá đề xuất Jenkins + SonarQube, luận điểm thuyết phục team, và kế hoạch đề xuất.
> Mỗi mục được gắn nhãn **[fact]** (đã kiểm chứng bằng lệnh, xem §11) hoặc **[analysis]** (suy luận / kiến thức
> chung — chưa kiểm chứng trong session, reviewer nên verify lại nếu dùng làm luận điểm chính).

- Ngày tạo: 2026-11-09. Lần review + verify thứ 2: 2026-11-09 (Claude Code), đã sửa các lỗi fact của bản đầu (§10).
- Nhánh tích hợp: `merge-version-mc4` @ `3459117` (FE), `merge-version-sc4` @ `9cb6d07` (BE).
- `origin/production`: FE `3e86c7b`, BE `eb9d918`. Bản đang chạy: FE `v1.0.6`, BE `v1.0.10`.
- Working tree khi đọc: FE `feat/podivo-seo-branding`, BE `chore/dozzle-label-filter` — file workflow giống nhánh tích hợp.

---

## 1. Yêu cầu của user

1. Thêm **kiểm tra security của code trước khi deploy**; **fail thì không cho deploy**.
2. Định hướng ban đầu (của team): **Jenkins + SonarQube**. Sau đó cân nhắc làm security check ngay trong **GitHub Actions**.
3. User là người mới — cần AI phản biện thẳng thắn.
4. Vấn đề hiện tại: **cần luận điểm để thuyết phục team không dùng combo Jenkins + SonarQube** (§6).

**Kết luận rút gọn:** mục tiêu đúng. Jenkins là dư thừa và làm giảm bảo mật. SonarQube Community không bắt được
lỗi nghiêm trọng nhất đang tồn tại. Hướng tốt nhất: GitHub Actions + bộ công cụ free (audit, gitleaks, Trivy,
CodeQL, Dependabot); nếu cần "Sonar" cho báo cáo đồ án thì dùng SonarCloud.

**Việc gấp nhất KHÔNG phải dựng gate, mà là vá lỗ hổng critical đang chạy trên production (§3).**

---

## 2. Bối cảnh hệ thống [fact]

| Hạng mục | CAPSTONE_FE | CAPSTONE_BE |
|---|---|---|
| Stack | Next.js 16.0.7 + React 19 + pnpm (chỉ có `pnpm-lock.yaml`) | .NET 8 (SDK 8.0.408 rollForward latestPatch) + media-worker Node 22 (npm, `package-lock.json`) |
| Repo | `3h4524/CAPSTONE_FE`, **public**, owner là **User** (không phải org) | `3h4524/CAPSTONE_BE`, **public**, owner là **User** |
| Quyền của user hiện tại | `push`, **không phải admin** | `push`, **không phải admin** |
| CI | `ci.yml`: PR + push `[main, dev, production]` — lint/typecheck/test/build | `backend-ci.yml`: mọi PR + push `[main, production]` — unit+coverage, integration (Postgres+Redis), media-worker test, Flyway |
| Deploy | `deploy-prod.yml`: tag `v*` + `workflow_dispatch` | `deploy-prod.yml`: tag `v*` + `workflow_dispatch` (input `target: api|infra|all`) |
| Luồng deploy | `guard` → `image` (install/lint/tsc/test + build & push) → `deploy` → smoke `curl https://$APP_DOMAIN/` | `guard` → `test` → `images` (api + media-worker) → `deploy` → smoke `curl https://$APP_DOMAIN/health` |
| VM production | dùng chung | `e2-standard-2` (2 vCPU / 8 GB RAM); tổng `mem_limit` trong `deploy/compose.yml` ≈ 8.2 GB |

- Auth deploy: **Workload Identity Federation** (keyless), SA `apcs-deployer@apcs-prod.iam.gserviceaccount.com`, workflow có `id-token: write`.
- `guard` chỉ kiểm tra commit của tag nằm trên `production`.
- **Rollback**: `workflow_dispatch` chọn tag cũ → job `image`/`test`/`images` bị skip, `deploy` vẫn chạy nhờ điều kiện
  `needs.image.result == 'skipped'` khi `github.event_name == 'workflow_dispatch'`.
- `docs/DEPLOYMENT.md` (BE): *"There is no approval step: a `v*` tag whose commit is on `production` deploys"*.
- `production` và `main` của cả 2 repo: `protected=false`, `rulesets = []` → không có branch protection, không có tag protection.
- Không có `.github/dependabot.yml` ở cả 2 repo.
- CI và Deploy chạy **song song, độc lập**: run thật BE `v1.0.10` — Backend CI 02:44:29, Deploy 02:44:32 (cách 3 giây);
  Deploy không chờ hay đọc kết quả CI.

## 3. Baseline quét thật — 2026-11-09 [fact]

### 3.1 Dependency vulnerabilities

| Phạm vi | Lệnh | Kết quả |
|---|---|---|
| FE (prod deps) | `pnpm audit --prod` | **102**: 4 critical, 57 high, 35 moderate, 6 low |
| FE (all deps) | `pnpm audit` | 123: 4 critical, 69 high |
| BE (.NET) | `dotnet list Capstone.sln package --vulnerable --include-transitive` | **2 high** |
| media-worker | `npm audit --omit=dev` | 16: 10 high, 6 moderate |

**FE — critical/high theo package (prod):** `next` (4 critical + 16 high), `axios` 7, `brace-expansion` 10, `fast-uri` 8,
`follow-redirects` 3, `minimatch` 3, `nanoid` 3, `sharp` 3, `postcss` 2, `source-map-js` 1, `zod` 1.

**4 critical của `next@16.0.7` (đang chạy production v1.0.6):**
- Unauthenticated RCE in Image Optimization (vá ở `>=16.3.3`)
- Unauthenticated RCE on windows-hosted server (vá ở `>=16.3.3`; không áp dụng vì VM là Linux)
- Unauthenticated RCE in Image Optimization (vá ở `>=16.4.1`)
- Unauthenticated RCE in `use cache` function (vá ở `>=16.4.1`)
- FE có cấu hình `images` trong `next.config.ts` → Image Optimization đang được dùng.
- → **Cần nâng `next` lên `>=16.4.1`**. `axios` cần `>=1.20.0` (hiện `^1.19.0`).

**BE:**
- `SixLabors.ImageSharp` 3.1.12 (top-level trong `Infrastructure`, transitive trong `API`) — High, GHSA-v76p-62qx-wwq2
- `System.Security.Cryptography.Pkcs` 8.0.1 (transitive) — High, GHSA-846f-f764-76mx → cần thêm `PackageReference` tường minh bản đã vá

**media-worker:** `@remotion/*` (bundler, cli, studio, media, openai-whisper, elevenlabs…) và `zod` — high.

### 3.2 Exit code của các lệnh audit (đã test)

| Lệnh | Có lỗ hổng | Sạch | Ghi chú |
|---|---|---|---|
| `dotnet list package --vulnerable` (SDK 8.0.425) | exit **1** | exit **0** (test trên `Domain.csproj`) | dùng làm gate trực tiếp được, không cần `NuGetAudit` |
| `pnpm audit --prod --audit-level=high` | exit **1** | — | |
| `pnpm audit --prod` (không set level) | xem lại; trong test bị pipe qua `tail` nên chưa đo chính xác | — | khi implement nên luôn set `--audit-level` |

### 3.3 gitleaks — quét toàn lịch sử git (gitleaks 8.x local)

7 finding, **tất cả là false-positive** → chỉ cần `.gitleaksignore` (fingerprint) hoặc allowlist trong `.gitleaks.toml`:

| Repo | Rule | File:line | Commit | Nội dung |
|---|---|---|---|---|
| FE | generic-api-key | `src/components/opportunities/market-charts.tsx:409` | `ca152563` | `dataKey="favoritesPer30Days"` |
| FE | generic-api-key | `src/components/opportunities/market-charts.tsx:249` | `bec9e667` | như trên |
| BE | generic-api-key | `Application/Features/Workflows/VideoPromptPreparationService.cs:250` | `bf7ac761` | `part.Key == "h3_soundscape"` |
| BE | generic-api-key | `tests/APCS.Application.UnitTests/Features/Workflows/MiniMaxH3PromptTests.cs:144` | `bf7ac761` | như trên |
| BE | generic-api-key | `tests/APCS.IntegrationTests/TestSupport/TestEnvironment.cs:35` | `cdb32044` | signing key dummy cho integration test |
| BE | generic-api-key | `tests/APCS.Application.UnitTests/Features/Workflows/WorkflowRunServiceTests.cs:343` | `fc6756f2` | `ThumbnailStorageKey = "private/thumbnail"` |
| BE | curl-auth-header | `.agent/skills/auth0-aspnetcore-api/SKILL.md:154` | `9dc8c23d` | ví dụ curl localhost |

### 3.4 Hệ quả

**Nếu bật gate ngay hôm nay với ngưỡng `high`, cả 2 repo bị chặn deploy.** Phải vá trước (§8 Bước 0), hoặc bắt đầu
với ngưỡng `critical` rồi siết dần.

## 4. Chỗ chèn security gate đang THIẾU [fact + analysis]

- **CI fail không cản được gì**: không có branch protection/ruleset → PR đỏ vẫn merge được; push thẳng lên
  `production` vẫn được.
- **Deploy không đọc kết quả CI**: tag của commit chưa qua check nào vẫn deploy.
- **Tag không được bảo vệ**: ai có quyền `push` cũng tạo/xoá/di chuyển được tag `v*` → trigger deploy.
- Hai điểm chèn:
  - **DEPLOY GATE** — job `security` trong `deploy-prod.yml`; `deploy` thêm `needs: security`. Đây là gate duy nhất
    **chặn thật** mà không cần quyền admin repo.
  - **MERGE GATE** — job `security` trong `ci.yml`/`backend-ci.yml` + ruleset trên `production` (require PR +
    required status checks). **Cần owner `3h4524` cấu hình** (user hiện tại không phải admin).

## 5. Đánh giá Jenkins + SonarQube

### 5.1 Jenkins — BÁC BỎ (trừ khi môn học bắt buộc)

| Lý do | Giải thích | Nhãn |
|---|---|---|
| Jenkins không quét gì | Chỉ là runner; công cụ quét chạy bên trong, GitHub Actions chạy y hệt | analysis |
| Không có chỗ chạy | VM `e2-standard-2` 8 GB đã cấp ~8.2 GB `mem_limit`; Jenkins cần thêm ~1–2 GB → phải thuê VM mới (tốn tiền GCP) hoặc chen vào VM prod (rủi ro sập app) | fact (VM/limits) + analysis (RAM Jenkins) |
| Giảm bảo mật auth | Hiện dùng WIF keyless. Jenkins tự host gần như phải dùng SA key JSON lưu trong Jenkins → tụt một bậc | analysis |
| Tăng attack surface | Cần endpoint public nhận webhook GitHub; Jenkins + plugin có lịch sử nhiều CVE | analysis |
| Pipeline chia 2 nơi | GitHub Actions đã đủ build/test/deploy; thêm Jenkins = 2 nơi giữ logic, ai dựng thì người đó phải bảo trì | analysis |

### 5.2 SonarQube Community (tự host) — KHÔNG đạt mục tiêu

| Hạn chế | Hệ quả với repo này | Nhãn |
|---|---|---|
| Không có SCA (quét lỗ hổng dependency) — tính năng này thuộc gói trả phí (Sonar Advanced Security) | **Không bắt được 4 RCE critical của `next@16.0.7`**, 2 high của BE, 10 high của media-worker | analysis — cần verify docs Sonar |
| Không phân tích PR/branch (chỉ branch chính) — PR analysis từ Developer Edition | Không làm merge gate đúng nghĩa | analysis — cần verify docs Sonar |
| Taint analysis (injection) cho C# từ Developer Edition | Quét security .NET nông | analysis — cần verify docs Sonar |
| Cần server riêng ~2–4 GB (Elasticsearch + Postgres) | Cùng vấn đề RAM như Jenkins | analysis |
| Không quét Docker image, secret chỉ phần nào | Thiếu lớp Trivy/gitleaks | analysis |

### 5.3 SonarCloud (SaaS) — chấp nhận được nếu cần "Sonar"

Cùng hãng, cùng UI, quality gate; free cho repo public; có PR analysis; không cần server. Trùng vai trò khá nhiều với
CodeQL → **optional, chế độ chỉ báo cáo**. [analysis]

## 6. Luận điểm thuyết phục team không dùng Jenkins + SonarQube

**Nguyên tắc:** không tranh luận "tool nào hay hơn" — kéo về mục tiêu *"chặn deploy khi có lỗ hổng"* và cho thấy combo
đó không đạt mục tiêu, còn tốn tiền + giảm bảo mật.

### 6.1 Ba luận điểm, theo thứ tự sức nặng

1. **Bằng chứng thật (mạnh nhất):** production đang có 4 RCE critical trong Next.js. `pnpm audit` (free) bắt được
   ngay; SonarQube Community không bắt được. *"Nếu tuần trước dựng Jenkins + SonarQube rồi, lỗi RCE đang chạy trên
   podivo.io.vn vẫn lọt."*
2. **Chi phí:** VM đã full RAM → Jenkins + SonarQube buộc thuê VM mới hoặc làm sập prod. GitHub Actions free cho
   repo public.
3. **Rủi ro:** Jenkins mở thêm endpoint public, buộc bỏ WIF keyless sang SA key, logic CI chia 2 nơi.

### 6.2 Nhượng bộ để người đề xuất không mất mặt

- Muốn "Sonar" → **SonarCloud** (cùng hãng, free, không server, có PR analysis).
- Muốn "pipeline CI/CD chuyên nghiệp" → vẽ sơ đồ
  `PR → security gate → merge → tag → security gate → deploy` trên GitHub Actions.

### 6.3 Trường hợp duy nhất nên chịu thua

Nếu **giảng viên / đề cương bắt buộc Jenkins** → đó là ràng buộc, không phải lựa chọn kỹ thuật. **Hỏi câu này trước
khi tranh luận.** Khi đó: chuyển toàn bộ pipeline sang Jenkins (không chạy song song), và vẫn phải thêm audit /
gitleaks / Trivy vì Sonar không thay được.

### 6.4 Script nói trong họp (~30 giây)

> "Mục tiêu là chặn deploy khi có lỗ hổng. Em đã quét thử: production đang có 4 lỗi RCE critical trong Next.js.
> SonarQube bản free không bắt được loại này, còn công cụ free trong GitHub Actions bắt được ngay. Jenkins + SonarQube
> cần thêm VM khoảng 4–6 GB RAM trong khi VM hiện tại đã dùng hết 8 GB, và còn bắt mình bỏ cơ chế đăng nhập không
> key đang dùng. Nếu cần Sonar trong báo cáo thì dùng SonarCloud, free và không cần server."

### 6.5 Show, don't tell

Mở 1 PR demo có job `security` chạy `pnpm audit --prod --audit-level=critical` → check đỏ vì `next@16.0.7`.
Một check đỏ trên màn hình thuyết phục hơn slide.

### 6.6 Phản biện dự kiến

| Team nói | Trả lời |
|---|---|
| "Jenkins là chuẩn công nghiệp" | GitHub Actions cũng là chuẩn công nghiệp; repo đã dùng nó cho deploy với WIF. Đổi runner không thêm lớp bảo mật nào. |
| "SonarQube có security rules" | Có, nhưng bản free không quét dependency — chính là nơi lỗi critical thật đang nằm (§3.1). |
| "Cho vào báo cáo đồ án nhìn xịn" | SonarCloud cho dashboard/quality gate y hệt, free. Sơ đồ pipeline GitHub Actions + 5 lớp quét còn đầy đủ hơn. |
| "Tự host thì chủ động dữ liệu" | Repo đã public; không có dữ liệu nào cần giấu khỏi SaaS quét code. |

## 7. Bộ công cụ đề xuất (GitHub Actions, free, 0 infra)

| # | Lớp | Công cụ | Vị trí | Ghi chú |
|---|---|---|---|---|
| 1 | Dependency | FE `pnpm audit --prod --audit-level=<lvl>`; BE `dotnet list Capstone.sln package --vulnerable --include-transitive`; media-worker `npm audit --omit=dev --audit-level=<lvl>` | job `security` trong deploy + CI | exit code đã test (§3.2) |
| 2 | Secret | gitleaks (`fetch-depth: 0`) + `.gitleaksignore` cho 7 FP (§3.3) | job `security` | `gitleaks-action` free cho owner là User; hoặc chạy binary pin version |
| 3 | Image | Trivy quét image (CRITICAL[,HIGH], `--ignore-unfixed`) | deploy | xem §9 về cách chèn |
| 4 | SAST | **CodeQL default setup** (bật trong Settings, không cần yaml); C# dùng `build-mode: none` | owner bật | free cho public repo |
| 5 | Update | Dependabot alerts + security updates + `.github/dependabot.yml` (nuget, npm cho FE và `media-worker/`, github-actions, docker) | owner bật + file trong repo | |
| 6 | Secret (GitHub) | Secret scanning + push protection | owner bật | |
| 7 | (optional) | SonarCloud, chế độ chỉ báo cáo | CI | chỉ nếu team/môn học cần "Sonar" |

Không cần ngay: DAST (OWASP ZAP).

## 8. Kế hoạch đề xuất (theo thứ tự)

**Bước 0 — Vá ngay (độc lập với gate, gấp nhất):**
- FE: `next` → `>=16.4.1`, `axios` → `>=1.20.0`; chạy lại `pnpm audit --prod`, xử lý phần còn lại (nhiều cái là
  transitive — có thể cần `pnpm.overrides`).
- BE: nâng `SixLabors.ImageSharp`; thêm `PackageReference` tường minh `System.Security.Cryptography.Pkcs` bản đã vá.
- media-worker: đánh giá nâng `@remotion/*` + `zod`.
- Release tag mới qua flow bình thường (feature → production → tag). Làm trên nhánh `fix/*`, không đụng `merge-version-*`.

**Bước 1 — DEPLOY GATE (tự làm được, không cần admin):**
- Job `security` trong `deploy-prod.yml` cả 2 repo, `needs: guard`, chạy song song `test`/`image`.
- `deploy` thêm `needs: security`; giữ nguyên nhánh cho phép skip khi `workflow_dispatch` (rollback) (§9).
- Ngưỡng: ban đầu **fail ở critical**, high chỉ cảnh báo (in ra `$GITHUB_STEP_SUMMARY`). Siết lên high khi đã dọn
  xong FE + media-worker. Siết ngay → team bị chặn liên tục → tìm cách bypass.

**Bước 2 — MERGE GATE:**
- Copy job `security` sang `ci.yml` / `backend-ci.yml` (feedback sớm trên PR).
- Nhờ owner `3h4524` tạo ruleset: `production` require PR + required status checks (bao gồm `security`);
  tag ruleset cho `v*` (giới hạn create/delete/update).

**Bước 3 — Settings (owner bật):** Dependabot, secret scanning + push protection, CodeQL default setup.

**Optional:** SonarCloud chỉ báo cáo; GitHub environment `production` + required reviewers (thay đổi quy trình
"no approval step" → team quyết).

## 9. Lưu ý kỹ thuật khi implement [analysis]

1. **Rollback path:** job `security` (giống `image`/`test`) phải `if: github.event_name == 'push'`, và điều kiện
   `deploy` cho phép `needs.security.result == 'skipped'` **chỉ khi** `workflow_dispatch`. Không làm vậy thì mất
   rollback, hoặc mở lỗ bypass gate.
2. **Trivy:** hiện `docker/build-push-action` có `push: true` — build xong push luôn, không có chỗ scan trước push.
   Hai cách:
   - (a) build `load: true` → Trivy scan local → push (đổi cấu trúc step, mất một phần lợi ích cache).
   - (b) **khuyến nghị:** giữ nguyên push, thêm job `scan-image` quét `REGISTRY/...:${{ github.sha }}` (cần auth
     WIF để pull), `deploy` `needs: scan-image`. Image đã push nhưng không deploy thì vô hại vì `release.sh` chỉ pull
     theo tag được release.
3. **Pin action theo commit SHA** cho action bên thứ ba (trivy, gitleaks, …) trong `deploy-prod.yml` — workflow có
   `id-token: write` (đăng nhập GCP được), tag `@vX` có thể bị đổi.
4. **gitleaks:** quét full history ở CI lần đầu; sau đó có thể quét theo range (từ tag trước đến HEAD) cho nhanh.
   Commit `.gitleaksignore` với fingerprint của 7 FP.
5. **pnpm audit:** luôn set `--audit-level`; cân nhắc `--prod` (dev-deps không vào image runtime — nhưng có chạy lúc
   build, nên đây là đánh đổi có chủ đích).
6. **SDK .NET trên runner:** `global.json` `8.0.408` + `latestPatch` → runner dùng 8.0.4xx mới nhất; exit code đã test
   trên 8.0.425.
7. **Concurrency:** deploy đang `group: deploy-prod`, thêm job không ảnh hưởng.

## 10. Đính chính so với bản report đầu

| Bản đầu | Đúng là |
|---|---|
| "production chưa được bảo vệ — API protection trả 404" | Kết luận đúng, bằng chứng sai: user không phải admin nên endpoint protection luôn 404. Bằng chứng đúng: `branches/production` → `protected=false`, `rulesets` → `[]` |
| Smoke test cả 2 repo curl `/health` | Chỉ BE dùng `/health`; FE curl `https://$APP_DOMAIN/` |
| FE có cả `pnpm-lock.yaml` và `package-lock.json` | Chỉ có `pnpm-lock.yaml` (trên `production` và `merge-version-mc4`) |
| Exit code `dotnet list package --vulnerable` chưa rõ, có thể cần `NuGetAudit` | Đã test: 1 khi có lỗ hổng, 0 khi sạch → dùng trực tiếp |
| Trivy "quét trước khi push" | Không chèn được với cấu trúc hiện tại; xem §9.2 |
| CodeQL workflow riêng, 10–20 phút | Dùng default setup; C# `build-mode: none` nhanh hơn nhiều |
| Thiếu | Baseline thật (§3), rollback path, tag protection, user không phải admin, pin SHA, hạn chế cụ thể của SonarQube Community |

## 11. Verification log (chạy lại được)

```bash
# Repo, owner type, quyền của token
gh api repos/3h4524/CAPSTONE_FE --jq '{owner_type:.owner.type, visibility, perms:.permissions}'
gh api repos/3h4524/CAPSTONE_BE --jq '{owner_type:.owner.type, visibility, perms:.permissions}'
# → owner_type "User", visibility "public", admin:false, push:true

# Branch protection / rulesets (đọc được không cần admin)
gh api repos/3h4524/CAPSTONE_FE/branches/production --jq .protected   # false
gh api repos/3h4524/CAPSTONE_BE/branches/production --jq .protected   # false
gh api repos/3h4524/CAPSTONE_FE/rulesets                              # []
gh api repos/3h4524/CAPSTONE_FE/rules/branches/production             # []
# (tương tự cho BE → [] / [])

# CI và Deploy chạy song song
gh api "repos/3h4524/CAPSTONE_BE/actions/runs?per_page=5&event=push" \
  --jq '.workflow_runs[]|[.name,.head_branch,.conclusion,.created_at]|@tsv'

# Lockfile FE
git -C ~/fpt/CAPSTONE_FE ls-tree --name-only origin/production | grep -i lock   # chỉ pnpm-lock.yaml

# Phiên bản đang chạy
git -C ~/fpt/CAPSTONE_FE show v1.0.6:package.json | grep '"next"'               # 16.0.7

# Dependency audit
cd ~/fpt/CAPSTONE_FE && pnpm audit --prod; pnpm audit --prod --audit-level=high; echo $?   # 1
cd ~/fpt/CAPSTONE_BE && dotnet restore Capstone.sln && \
  dotnet list Capstone.sln package --vulnerable --include-transitive; echo $?               # 1
dotnet list Domain/Domain.csproj package --vulnerable; echo $?                              # 0
cd ~/fpt/CAPSTONE_BE/media-worker && npm audit --omit=dev

# gitleaks toàn lịch sử
cd ~/fpt/CAPSTONE_FE && gitleaks git . --redact --report-format json --report-path /tmp/gl-fe.json
cd ~/fpt/CAPSTONE_BE && gitleaks git . --redact --report-format json --report-path /tmp/gl-be.json

# VM + memory
grep -n "e2-standard" ~/fpt/CAPSTONE_BE/docs/DEPLOYMENT.md
grep -n "mem_limit" ~/fpt/CAPSTONE_BE/deploy/compose.yml

# "No approval step"
git -C ~/fpt/CAPSTONE_BE show merge-version-sc4:docs/DEPLOYMENT.md | grep -n approval
```

Chưa xác minh được (cần owner xem UI Settings → Code security): trạng thái Dependabot alerts, secret scanning,
push protection, CodeQL default setup (API trả 404/403/null với token không phải admin).

## 12. Câu hỏi còn mở (cần user/team chốt)

1. Môn học/giảng viên **có bắt buộc Jenkins/SonarQube** không? (quyết định toàn bộ §5–6)
2. Hướng: (a) GitHub Actions + free tools; (b) (a) + SonarCloud báo cáo; (c) Jenkins nếu bắt buộc.
3. Ngưỡng gate ban đầu: critical (khuyến nghị) hay high.
4. Có thêm approval step (environment + required reviewers) không?
5. Ai liên hệ owner `3h4524` để bật ruleset/Settings?
6. Bước 0 (vá `next`/`axios`/ImageSharp/Pkcs) làm ngay hay chờ chốt gate? — khuyến nghị: **làm ngay**.
