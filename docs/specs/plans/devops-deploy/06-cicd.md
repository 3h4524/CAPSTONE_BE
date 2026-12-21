# 06 — CI/CD (GitHub Actions)

## Secrets & variables (👤 ông nhập, 🤖 viết danh sách vào `docs/DEPLOYMENT.md`)

**BE repo — Environment `production`** (required reviewer = ông, deployment branches/tags: `v*`):
- `PROD_SSH_HOST`, `PROD_SSH_USER` (= `deploy`), `PROD_SSH_KEY` (private key `apcs_deploy`), `PROD_SSH_KNOWN_HOSTS` (`ssh-keyscan` của VM)
- `FLYWAY_PROD_PASSWORD` (role `apcs_migrator` trên postgres-prod)

**BE repo — repo-level**:
- Secrets: `DEV_SSH_HOST`, `DEV_SSH_USER`, `DEV_SSH_KEY`, `DEV_SSH_KNOWN_HOSTS` (cùng VM, có thể trùng giá trị prod nhưng tách tên để sau này đổi), `FLYWAY_DEV_PASSWORD`
- Variable: **`DEV_MIGRATION_BRANCH`** = `merge-version-sc4` (ông đổi tay mỗi version)

**FE repo — Environment `production`**:
- `PROD_SSH_*` như trên
- Variables (build-time): `NEXT_PUBLIC_API_BASE_URL`, `NEXT_PUBLIC_SITE_URL` (= `https://<domain>`), `NEXT_PUBLIC_GOOGLE_CLIENT_ID`, `GOOGLE_ANALYTICS_MEASUREMENT_ID`

Image push dùng `GITHUB_TOKEN` (`permissions: packages: write`) — không cần PAT trong Actions.

## W1. BE — `migrate-dev.yml`

```yaml
on:
  push:
    paths: ["migrations/**"]
  workflow_dispatch:
jobs:
  migrate:
    if: github.ref_name == vars.DEV_MIGRATION_BRANCH
    concurrency: migrate-dev
```
Các bước: checkout → mở SSH tunnel `ssh -fN -L 15432:127.0.0.1:5432 deploy@host` → `docker run --network host -v $PWD/migrations:/flyway/sql flyway/flyway:11 -url=jdbc:postgresql://127.0.0.1:15432/apcs -user=apcs_migrator -password=$FLYWAY_DEV_PASSWORD -outOfOrder=true migrate` → `flyway info` vào `$GITHUB_STEP_SUMMARY`.

Dùng SSH tunnel (thay vì nối thẳng cổng public) để **sau go-live đóng 5432 không phải sửa workflow**.

## W2. BE — `deploy-prod.yml`

Trigger `push: tags: ["v*"]`, `environment: production`, `concurrency: deploy-prod`.

1. **Guard**: `git fetch origin production` → `git merge-base --is-ancestor $GITHUB_SHA origin/production` — fail nếu tag không nằm trên `production`.
2. **Test**: chạy lại build + unit test (nhanh, chặn tag lỗi).
3. **Build & push** `apcs-api:<tag>` + `apcs-media-worker:<tag>` (buildx, cache `type=gha`), thêm tag `latest-prod`.
4. **Sync deploy files**: `rsync deploy/ deploy@host:/opt/apcs/deploy/` (trừ `env/`).
5. **Backup trước deploy**: `ssh … docker compose run --rm backup /usr/local/bin/backup.sh --only prod --label predeploy-<tag>`.
6. **Migrate prod**: tunnel `15432 → 127.0.0.1:2510`, `flyway migrate` (như W1, DB prod). Fail → dừng, **không** đổi image.
7. **Deploy**: `ssh … /opt/apcs/deploy/scripts/deploy.sh api media-worker <tag>` (tự rollback image nếu không healthy).
8. **Smoke**: `curl -fsS https://<domain>/health` (retry 10×6 s).
9. Summary: tag, flyway info, image digest.

## W3. FE — `deploy-prod.yml`

Trigger `push: tags: ["v*"]`, `environment: production`.
1. Guard nhánh `production` như W2.
2. Lint + typecheck + test + build (tái dùng các bước `ci.yml`).
3. Build & push `apcs-fe:<tag>` với `--build-arg` từ environment variables.
4. `ssh … deploy.sh fe <tag>` → smoke `curl -fsS https://<domain>/`.

## W4. Sửa CI hiện có

- BE `backend-ci.yml`: thêm job `migrations` (`05` §3); thêm `production` vào `push.branches`.
- FE `ci.yml`: thêm `production` vào `push.branches`.

## Quy trình release (ghi vào `docs/DEPLOYMENT.md` của 2 repo)

```
merge-version-scN ──PR──▶ production ──git tag v1.2.0 && git push origin v1.2.0──▶ deploy-prod (chờ ông approve)
```
- Tag theo SemVer, FE và BE tag độc lập.
- Rollback app: chạy `deploy-prod` với tag cũ qua `workflow_dispatch` (input `tag`) **không chạy migrate**, hoặc `ssh … rollback.sh api`.

## Kiểm chứng

- [ ] Push migration thử lên nhánh ≠ `DEV_MIGRATION_BRANCH` → job **skipped**; lên đúng nhánh → dev DB có version mới.
- [ ] Tag trên commit không thuộc `production` → guard fail.
- [ ] Tag hợp lệ → chờ approve → deploy xong, `/health` 200, image tag đúng (`docker compose ps`).
- [ ] Cố tình deploy image hỏng (healthcheck fail) → tự rollback về tag cũ.
