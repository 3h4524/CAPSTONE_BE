# 01 — Environment

## Nhánh (làm trực tiếp trong repo gốc, KHÔNG dùng worktree)

| Repo | Đường dẫn | Nhánh đang làm | Nhánh chung của sprint (base + PR target) |
|---|---|---|---|
| BE | `~/fpt/CAPSTONE_BE` | `feat/assistant-chatbot` | `merge-version-sc3` |
| FE | `~/fpt/CAPSTONE_FE` | `feat/workflow-chatbot` | `merge-version-mc3` |

Cả hai nhánh đã được tạo từ commit mới nhất của nhánh chung (FE `5440ca5`, BE `b651574`). BE đã có sẵn 1 commit `chore: log unsent email body at debug level when smtp is not configured` (để OTP admin in ra console). FE có 2 file rule chưa commit (commit ở F0).

Cập nhật base khi cần (nhánh chung có thể có commit mới của team):

```bash
cd ~/fpt/CAPSTONE_BE && git fetch origin && git rebase origin/merge-version-sc3
cd ~/fpt/CAPSTONE_FE && git fetch origin && git rebase origin/merge-version-mc3
```

Rebase conflict → dừng, báo user. Không `git push --force`. Không push khi chưa được user cho phép.

## ⚠️ AN TOÀN DB: `.env` gốc của BE trỏ vào Neon (dùng chung)

- `~/fpt/CAPSTONE_BE/.env` chứa chuỗi kết nối **Neon thật**, SMTP thật, Cloudinary, PayOS. **KHÔNG sửa, KHÔNG in, KHÔNG commit** file này.
- `DotEnvLoader` đọc `.env` đó nhưng **không ghi đè biến môi trường đã tồn tại**. Vì vậy mọi lệnh có chạm DB/ứng dụng BE PHẢI chạy qua các script dưới đây, chúng export sẵn biến môi trường local (DB local, SMTP rỗng, Gemini key):

| Script | Dùng để |
|---|---|
| `~/fpt/.local-db/run-be.sh` | Chạy API BE ở **http://localhost:5291** (env `Local`, DB local) |
| `~/fpt/.local-db/run-fe.sh` | Chạy FE ở **http://localhost:3001**, API base `http://localhost:5291` |
| `~/fpt/.local-db/with-local-env.sh <lệnh...>` | Chạy 1 lệnh bất kỳ với env local, ví dụ `dotnet ef ...` |

- `dotnet test` (unit test) không chạm DB nên chạy bình thường, nhưng nếu cần chắc chắn thì cũng chạy qua `with-local-env.sh`.
- Cấm chạy `dotnet run`/`dotnet ef` trần trong `~/fpt/CAPSTONE_BE`.

## Ports

| Service | Port |
|---|---|
| BE | 5291 |
| FE | 3001 |
| DB local (Docker `apcs-local-pg`, pgvector) | 5433 (user `postgres`, password `password`, db `apcs`) |
| Redis local | 6379 |

(Postgres 18 của Windows chiếm 5432 và không có pgvector, nên DB local nằm ở 5433.)

## Công cụ

```bash
export DOTNET_ROOT=$HOME/.dotnet
PNPM=/home/nhat/.nvm/versions/node/v22.20.0/bin/pnpm
dotnet tool install --global dotnet-ef --version 9.0.1
export PATH="$PATH:$HOME/.dotnet/tools"
```

- `pnpm` đầu tiên trên PATH bị hỏng → luôn dùng `$PNPM`.
- Không có `pwsh` → không chạy được `scripts/*.ps1`. Dùng lệnh bash tương đương trong `03-backend.md` (B1).
- Docker: nếu `docker` báo không tìm thấy trong WSL thì Docker Desktop đang tắt → báo user bật (hoặc `powershell.exe -NoProfile -Command "Start-Process 'C:\Program Files\Docker\Docker\Docker Desktop.exe'"` rồi chờ ~20s), sau đó `docker start apcs-local-pg`.

## DB local

```bash
docker start apcs-local-pg
PGPASSWORD=password psql -h localhost -p 5433 -U postgres -d apcs -c "select count(*) from information_schema.tables where table_schema='public';"
```

Restore lại từ đầu (khi DB hỏng):

```bash
docker exec apcs-local-pg dropdb -U postgres --if-exists apcs
docker exec apcs-local-pg createdb -U postgres apcs
docker cp ~/fpt/.local-db/neon-2026-10-29.dump apcs-local-pg:/tmp/neon.dump
docker exec apcs-local-pg pg_restore -U postgres -d apcs --no-owner --no-privileges /tmp/neon.dump
```

Sau khi restore phải chạy lại `scripts/sql/assistant-chatbot.sql` (B1) và seed lại 2 tài khoản test (xem dưới).

## Gemini API key

Đã nằm trong `~/fpt/.local-db/be-local.env` (`Gemini__Embeddings__ApiKey`), được `run-be.sh`/`with-local-env.sh` nạp. B0 spike lấy key bằng:

```bash
SPIKE_GEMINI_KEY="$(. ~/fpt/.local-db/be-local.env; echo "$Gemini__Embeddings__ApiKey")" dotnet run
```

Key này miễn phí và user cho phép public, nhưng vẫn **không** commit vào repo và không ghi vào file trong repo.

## Tài khoản test (đã seed vào DB local, email đã xác minh, status active)

| Vai trò | Email | Password |
|---|---|---|
| Seller | `seller.test@apcs.local` | `Test@12345` |
| Admin | `admin.test@apcs.local` | `Test@12345` |

- Admin đăng nhập qua 2FA email. SMTP đã tắt ở env local, nên **mã OTP được in ra log của BE** (mức Debug):

  ```bash
  grep -A2 "Unsent email body" /tmp/be-chatbot.log | tail -4
  ```

  Dòng có `Your administrator verification code is: NNNNNN`. Mã hết hạn sau 5 phút. Luồng: `POST /api/auth/login` → `{ requiresTwoFactor: true, tempToken }` → gọi endpoint verify 2FA (xem `AuthController`/`AdminTwoFactor` để biết đường dẫn và body).
- Seller chưa có dữ liệu gì thêm. Khi cần batch/product/workflow cho kịch bản test, tạo qua API hoặc UI bằng tài khoản seller này.

## Chạy BE

```bash
(setsid ~/fpt/.local-db/run-be.sh > /tmp/be-chatbot.log 2>&1 &)
for i in $(seq 1 60); do [ "$(curl -s -o /dev/null -w '%{http_code}' http://localhost:5291/api/workflows/capabilities)" = 401 ] && echo up && break; sleep 3; done
```

Kỳ vọng `401` (chưa đăng nhập). Warning `Failed to determine the https port for redirect` là bình thường.

Dừng: tìm PID theo port rồi `kill` đúng PID đó:

```bash
kill "$(ss -ltnp | grep ':5291 ' | grep -o 'pid=[0-9]*' | head -1 | cut -d= -f2)"
```

**CẤM** `pkill -f`, `killall`, `pkill -n`.

## Chạy FE

```bash
cd ~/fpt/CAPSTONE_FE && $PNPM install --frozen-lockfile
(setsid ~/fpt/.local-db/run-fe.sh > /tmp/fe-chatbot.log 2>&1 &)
```

Mở `http://localhost:3001`. Dừng bằng PID theo port 3001 như trên.

## Đăng nhập bằng curl (seller)

```bash
curl -s -c /tmp/seller.jar -H 'Content-Type: application/json' \
  -d '{"email":"seller.test@apcs.local","password":"Test@12345"}' http://localhost:5291/api/auth/login -o /dev/null -w "%{http_code}\n"
```

Kỳ vọng `200`; dùng `-b /tmp/seller.jar` cho các request sau.
