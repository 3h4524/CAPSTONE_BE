# Plan: APCS Assistant Chatbot (FAQ RAG + Workflow Tool Calling)

Bộ plan này dành cho **opencode** thực thi. Đọc hết file này trước, sau đó làm theo đúng thứ tự phase. Không tự mở rộng scope.

## Thứ tự đọc

| File | Nội dung | Khi nào đọc |
|---|---|---|
| `README.md` | Luật làm việc, thứ tự phase, checkpoint | Đầu tiên |
| `01-environment.md` | Nhánh, an toàn DB, script chạy, tài khoản test, OTP | Trước Phase 0 |
| `02-architecture.md` | Kiến trúc, design pattern, contract, SSE protocol, data model | Trước khi code bất cứ thứ gì |
| `03-backend.md` | Task BE chi tiết theo phase (B0–B8) | Khi làm BE |
| `04-frontend.md` | Task FE chi tiết theo phase (F0–F7) | Khi làm FE (sau khi BE B6 xong) |
| `05-testing.md` | Danh sách test case BE + FE + kịch bản manual | Song song mỗi phase |
| `06-verification-and-done.md` | Lệnh verify, Definition of Done, PR | Cuối mỗi phase + cuối cùng |
| `faq-seed.md` | Nội dung FAQ để ingest vào RAG | Phase B8 |

## Scope (đã chốt với user)

1. **FAQ** dùng RAG có sẵn (`rag_documents/rag_chunks/rag_embeddings`, `IRagService.SearchAsync`), thêm content type `faq`.
2. **Tool calling**: truy vấn dữ liệu (workflow, run, batch, usage, subscription), sửa canvas workflow (client-side, undo được), điều hướng, và thao tác workflow có xác nhận (start run, run actions).
3. **Chips UX**: starter chips theo màn hình, choice chips khi agent hỏi lại, action chips cho confirm/apply/navigate.
4. Bot có mặt **toàn app** (layout seller + layout admin). Admin chỉ có FAQ; tool workflow chỉ dành cho Seller.

**Ngoài scope** (KHÔNG làm): chẩn đoán run nâng cao, rà listing theo policy, proactive notification, chuyển support ticket, eval set, feedback 👍/👎, action trả phí (AI shot quote), LangGraph/LangChain, Python.

## Luật bắt buộc cho opencode

1. **Không comment trong code.** Chỉ ngoại lệ: directive bắt buộc (`eslint-disable-next-line`...) hoặc "why" không thể diễn đạt bằng code. Không XML doc comment cho code mới trừ khi file đang sửa đã dùng chúng cho mọi member public (ví dụ `ISupportTicketService`); khi phân vân → không viết.
2. **Theo pattern có sẵn trước.** Trước khi tạo file mới, mở file mẫu được chỉ định trong plan và bắt chước naming, cấu trúc, error handling.
3. **Không sửa** `Domain/Entities/Generated/*` và `Infrastructure/Persistence/Generated/*` bằng tay. Chỉ thay đổi qua scaffold (Phase B1).
4. **TUYỆT ĐỐI không chạy SQL lên Neon.** Mọi SQL chỉ chạy lên DB local `localhost:5433/apcs`. Không đọc/in/commit `.env`. Không đổi `ConnectionStrings__DefaultConnection` trong `.env` của worktree.
5. **Chạy BE/FE chỉ qua** `~/fpt/.local-db/run-be.sh` / `run-fe.sh` / `with-local-env.sh` (xem `01-environment.md`). `.env` gốc của BE trỏ vào Neon thật: cấm sửa, cấm in, cấm chạy `dotnet run`/`dotnet ef` trần.
6. **Dừng tiến trình chỉ theo PID** của chính mình (`kill <pid>`). CẤM `pkill -f`, `killall`, `pkill -n` — sẽ giết nhầm tiến trình của session khác.
7. Không dùng `git stash` (có thể có thay đổi chưa commit của người khác trong repo).
8. Commit: **một dòng**, dạng `feat: ...`, `test: ...`, `docs: ...`, `chore: ...`, `fix: ...`, `refactor: ...`, < 200 ký tự, không body, không `Co-Authored-By`. Commit sau mỗi phase khi verify của phase đó xanh.
9. **Không push, không tạo PR** cho đến khi user yêu cầu. Khi được yêu cầu: PR BE vào `merge-version-sc3`, PR FE vào `merge-version-mc3`, không thêm dòng "🤖 Generated with ...".
10. FE: chỉ lint file mình sửa (`pnpm exec eslint <files> --fix` rồi `pnpm exec tsc --noEmit`); không `lint --fix` toàn codebase.
11. Thiếu thông tin hoặc plan mâu thuẫn với code thật → **dừng và hỏi user**, ghi rõ file:line mâu thuẫn. Không đoán API.
12. Không thêm package nào ngoài: BE `Google.GenAI 1.27.0`, `Microsoft.Extensions.AI 10.11.0` (chỉ vào `Infrastructure`). FE không thêm package (shadcn component còn thiếu thì `npx shadcn@latest add <name>`).

## Các phase và checkpoint

```
B0 Spike Gemini (cần API key)      → checkpoint: báo kết quả spike cho user
B1 Schema + scaffold (DB local)    → commit
B2 Abstraction AI + adapter Gemini → commit
B3 Core feature Assistant           → commit
B4 Tool query + FAQ content type    → commit
B5 Tool client/confirm/interaction  → commit
B6 API (controller, SSE, rate limit)→ commit
B7 Coverage + docs BE               → commit
B8 Ingest FAQ + manual verify BE    → checkpoint: báo user
F0 Setup FE + commit docs rule      → commit
F1 Types/schemas/constants/api/helpers → commit
F2 Stores                           → commit
F3 Hooks                            → commit
F4 Components + mount               → commit
F5 Admin RAG FAQ option             → commit
F6 Component tests                  → commit
F7 Manual verify FE + BE            → checkpoint: báo user
```

Mỗi phase kết thúc bằng: chạy lệnh verify trong `06-verification-and-done.md` → xanh → commit → ghi 3–5 dòng tóm tắt (đã làm gì, test nào chạy, có gì lệch plan).

## Trạng thái đã chuẩn bị sẵn (đã verify ngày 2026-10-29)

- Làm trực tiếp trong `~/fpt/CAPSTONE_BE` (nhánh `feat/assistant-chatbot` từ `merge-version-sc3` @ `b651574`, có 1 commit chore EmailService) và `~/fpt/CAPSTONE_FE` (nhánh `feat/workflow-chatbot` từ `merge-version-mc3` @ `5440ca5`, đang có 2 file rule docs chưa commit). Không còn worktree.
- DB local: Docker `apcs-local-pg` (pgvector), `localhost:5433`, db `apcs` = bản restore từ Neon (66 bảng). Backup: `~/fpt/.local-db/neon-2026-10-29.dump`. Redis local `6379`.
- Đã seed seller + admin test, Gemini key và SMTP-off đã cấu hình trong `~/fpt/.local-db/be-local.env`. Đăng nhập seller và OTP admin (in ra console) đã chạy thử OK.
- Baseline BE: `dotnet test Capstone.sln` xanh (Common 46, Domain 28, Infrastructure 386, Api 177, Application 1149; integration skip). Cần `export DOTNET_ROOT=$HOME/.dotnet`.
- `Google.GenAI 1.27.0` + `Microsoft.Extensions.AI 10.11.0` build được trên net8 trong `Infrastructure`. Code spike compile được: `/tmp/assistant-spike/Program.cs`.
- axios 1.19 fetch adapter hỗ trợ `responseType: "stream"`.
