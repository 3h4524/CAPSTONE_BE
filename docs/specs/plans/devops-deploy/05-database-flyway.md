# 05 — Database: 2 Postgres, role, Flyway, baseline

## §1. Role & quyền

**postgres-prod** (`deploy/postgres/prod/init/01-roles.sh`, chạy 1 lần khi volume trống):

| Role | Quyền | Dùng bởi |
|---|---|---|
| `postgres` (superuser) | tất cả | chỉ ông, qua `127.0.0.1:2510` / `docker exec` |
| `apcs_migrator` | owner schema `public`, DDL | Flyway (CD) |
| `apcs_app` | `SELECT, INSERT, UPDATE, DELETE` mọi bảng, `USAGE, SELECT` sequence | API |
| `apcs_backup` | `pg_read_all_data` | container backup |

- Tạo extension bằng superuser trước: `CREATE EXTENSION IF NOT EXISTS vector; CREATE EXTENSION IF NOT EXISTS "uuid-ossp";` (`vector` cần superuser).
- `ALTER DEFAULT PRIVILEGES FOR ROLE apcs_migrator IN SCHEMA public GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO apcs_app;` + tương tự cho sequences/functions → bảng tạo bởi migration mới tự có quyền cho app.

**postgres-dev**: giống trên, thêm group role `dev_rw` (= quyền của `apcs_app`) và login `dev_<tên>` cho từng dev (`pg-dev-user.sh`). **Không ai ngoài `apcs_migrator` có DDL** → dev muốn đổi schema bắt buộc viết migration (D10).

- Dev DB bật SSL (cert self-signed tạo lúc provision). Connection string dev:
  `Host=<ip-hoặc-domain>;Port=5432;Database=apcs;Username=dev_<tên>;Password=...;SSL Mode=Require;Trust Server Certificate=true;Maximum Pool Size=10`
- `Scaffold-Database.ps1` chỉ cần quyền đọc catalog → chạy được với `dev_<tên>`.

## §2. Cấu trúc Flyway trong repo BE

```
migrations/
├── V1__baseline.sql                         # schema-only từ dump Neon (D7)
├── V202611081030__add_xxx.sql               # migration mới
└── ...
deploy/flyway/flyway.toml                     # cấu hình chung
```

`flyway.toml`:
```toml
[flyway]
locations = ["filesystem:/flyway/sql"]
outOfOrder = true
validateMigrationNaming = true
baselineVersion = "1"
table = "flyway_schema_history"
```

- Image: `flyway/flyway:11` (kiểm tra bản mới nhất lúc làm; Flyway có thể cảnh báo PG 18 "newer than supported" — chấp nhận nếu migrate chạy đúng, ghi lại).
- Quy tắc viết migration (ghi vào `CONTRIBUTING.md`):
  1. Tên `V<yyyyMMddHHmm>__<snake_case>.sql`, giờ VN lúc tạo.
  2. **Không sửa** file đã merge (Flyway checksum sẽ fail) — sai thì viết migration mới.
  3. Backward-compatible (expand → deploy app → contract ở release sau) vì không rollback DB.
  4. Seed dữ liệu catalog cũng là migration (`INSERT ... ON CONFLICT DO NOTHING`).
  5. Sau khi migration lên dev DB → chạy `Scaffold-Database.ps1` → commit entity generated cùng PR.

## §3. CI kiểm migration (thêm job vào `.github/workflows/backend-ci.yml`)

Job `migrations`: service `pgvector/pgvector:pg18` trống → tạo extension → `flyway migrate` toàn bộ `migrations/` → `flyway validate`. Chạy trên mọi PR → migration hỏng bị chặn trước khi merge. (Integration test giữ nguyên `EnsureCreated`, không đổi.)

## §4. Tạo baseline từ dump Neon (👤 ông dump, 🤖 xử lý)

1. 👤 Ông: `pg_dump -Fc --no-owner --no-privileges "<neon-url>" -f apcs-neon-<yyyymmdd>.dump` → đặt vào `~/fpt/.local-db/` (đã gitignore ngoài repo). Ghi version `pg_dump` dùng (phải ≤ 18).
2. 🤖 `pg_restore --schema-only --no-owner --no-privileges -f migrations/V1__baseline.sql <dump>` rồi làm sạch:
   - bỏ `CREATE SCHEMA public`, `COMMENT ON SCHEMA public`, mọi thứ liên quan role `neon_superuser`/`cloud_admin`, publication/subscription của Neon;
   - đổi `CREATE EXTENSION` → `CREATE EXTENSION IF NOT EXISTS`;
   - giữ nguyên GIN/HNSW index, function, view.
3. 🤖 Kiểm: restore `V1__baseline.sql` vào pg18 trống → `dotnet ef dbcontext scaffold` ra entity **không diff** so với `Domain/Entities/Generated` hiện tại. Diff ≠ 0 → báo ông (Neon đã lệch so với code).

## §5. Dev DB — restore full dump

```bash
docker compose exec -T postgres-dev pg_restore -U apcs_migrator -d apcs --no-owner --no-privileges < apcs-neon-<date>.dump
docker run --rm --network apcs_apcs -v $PWD/migrations:/flyway/sql flyway/flyway:11 \
  -url=jdbc:postgresql://postgres-dev:5432/apcs -user=apcs_migrator -password=... baseline
```
Rồi chạy lại `GRANT`/default privileges (§1) vì bảng restore thuộc `apcs_migrator`.

## §6. Prod DB — schema sạch + seed catalog + admin thật

1. `flyway migrate` từ `V1` trên postgres-prod trống.
2. Seed catalog: restore dump vào DB tạm `apcs_scratch` trên postgres-dev → export bằng `\copy (SELECT ...)` các bảng catalog → import vào prod. **Danh sách bảng 🤖 lập từ dump, 👤 ông duyệt** trước khi chạy. Ứng viên: `roles`, `permissions`, `role_permissions`, `subscription_plans`, `plan_features` + bảng plan settings/feature catalog, style art presets, `design_templates` (chỉ bản hệ thống, `user_id IS NULL`), `mockup_templates`, `video_templates`, `music_tracks`, `translation_entries`, bảng RAG cho FAQ assistant.
3. Script hoá thành `deploy/scripts/seed-prod-catalog.sh` + `deploy/seed/catalog-tables.txt` để chạy lại khi chuyển subscription.
4. Admin thật: ông đăng ký qua UI (email thật) → `INSERT INTO user_roles` gán `Admin`/`Super Admin` bằng `psql` (🤖 viết sẵn câu lệnh). **Không dùng** admin demo trong `E2EOrchestrator`.
5. Drop `apcs_scratch`.

## Kiểm chứng

- [ ] `flyway info` trên dev: `1 | baseline | Baseline`; trên prod: `1 | baseline | Success`.
- [ ] `dev_<tên>` thử `CREATE TABLE x(id int)` → `permission denied`; `SELECT` OK.
- [ ] `apcs_app` không `DROP TABLE` được.
- [ ] Login seller/admin trên prod OK, trang pricing hiện đủ gói, template/preset hiển thị.
