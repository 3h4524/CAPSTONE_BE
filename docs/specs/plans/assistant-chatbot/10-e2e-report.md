# 10 — E2E report (opencode, 2026-11-13 01:16 +07)

Môi trường: BE `http://localhost:5291` (log `~/fpt/.local-db/podi-e2e/be.log`), FE `http://localhost:3100`, DB local `apcs_podi` (docker `apcs-local-pg`, 5433). Tài khoản seller `seller.test@apcs.local`. Cookie đăng nhập hết hạn trong quá trình chạy (gặp `HTTP Error 401` hai lần) và đã được đăng nhập lại bằng `python3 chat.py login` mỗi lần trước khi chạy tiếp.

Nguyên nhân trội: Gemini bị rate limit trên cả hai API key trong suốt khung giờ test — `be.log` lặp lại `Assistant API key 0/1 is rate limited, switching to key N` và `Assistant model stream failed with ClientError/ServerError on attempt 1-4`. Mọi chat call sau một lúc đều trả `assistant.model_unavailable` ("Podi is temporarily unavailable. Please try again."). Mỗi test chat bị ảnh hưởng đều đã được chờ 30–60s và chạy lại đúng quy định (tối đa 2 lần) trước khi ghi FLAKY.

| ID | Kết quả | Bằng chứng (output chính / ảnh) | Ghi chú |
|---|---|---|---|
| A1 | PASS | `stage=not_started`, `state=idle`, `nextStep="The workflow has not run yet. Offer to run it."`, `batchJobId=null` | |
| A2 | PASS | `TOOLS: run_workflow`; `CLIENT_ACTION {"kind":"run_workflow","payload":{"workflowId":"ac4d45fb-…","saveFirst":false,"warnings":["Add a Listing Content or Generate Video node before running the workflow."]}}`; `ANSWER: "Workflow này cần có thêm bước Generate Video (Tạo video) hoặc Listing content … Bạn có muốn tôi thêm một trong hai bước này vào workflow không?"` | Không nói run đã bắt đầu; có nói cần sửa gì. `CONV ab513f49-f72e-44a7-a235-5dcf8c7a8ffd` |
| A3 | PASS | Lần 1 `model_unavailable` → chờ 30s, lần 2 OK: `TOOLS: estimate_run_cost`; không CLIENT_ACTION/PENDING; `ANSWER: "Ước tính chi phí cho một lần chạy workflow này là $0,00 USD. Ứng dụng sẽ hiển thị và yêu cầu bạn xác nhận chi phí chính xác trước khi lượt chạy chính thức bắt đầu."` | Cần 1 retry do Gemini quá tải |
| A4 | FLAKY | 3 lần đều: `status retrying ×2` → `error {"code":"assistant.model_unavailable","message":"Podi is temporarily unavailable. Please try again."}`, `TOOLS: -`, `ANSWER: ` rỗng | Không thể kiểm chứng kỳ vọng (không CLIENT_ACTION save_workflow / ANSWER) |
| A5 | FLAKY | 3 lần đều `assistant.model_unavailable` như trên (dirty canvas) | Không thể kiểm chứng `CLIENT_ACTION kind=save_workflow` |
| A6 | FLAKY | `progress` trước chat: `stage=designs_ready`, `state=waiting_for_user`. Chat 3 lần: `search_faq ok=True` rồi `model_unavailable` | Không có PENDING `start_workflow_run`; nhưng cũng không có CLIENT_ACTION `navigate` → không đạt kỳ vọng |
| A7 | FLAKY | `progress 789884d0…` ghi lại: `stage=designs_ready`, `state=waiting_for_user`, `done=3/3`, `batchJobId=ce0da62b-bc66-4626-946d-f85c7bc0af15`. Chat 3 lần `model_unavailable` (`TOOLS: search_faq` rồi chết) | `get_run_progress` không được gọi; không có ANSWER |
| A8 | FLAKY | Lần 1 `model_unavailable`; lần 2 gặp `HTTP Error 401` (cookie hết hạn) → login lại; lần 3 `model_unavailable` | Không có CLIENT_ACTION nào; không kiểm chứng được thứ tự edit→run |
| B1 | FLAKY | `say::chạy workflow này` → `api POST 200 /api/assistant/chat` nhưng panel: "Podi is temporarily unavailable. Please try again." Nút `Run workflow` không xuất hiện → `click` timeout 30s. Fallback `click::Save and run` cũng timeout (nút đó không tồn tại trên canvas; top bar chỉ có `Run`). `dialog`/`dialog-cancel` không chạy. `shots/B1-1.png` | Chưa từng mở cost dialog; không có dòng `api POST .../batches/` hay `/start` vì các bước sau không chạy. Không có console error về zod/schema trong output |
| B2 | FLAKY | Chạy 2 lần. Step 1 luôn trả "Podi is temporarily unavailable…" → `click::Apply to canvas` timeout 30s, step 3/4 không chạy. `shots/B2-1.png` | Không thể kiểm chứng `api PUT 200 /api/workflows/789884d0-…` hay thẻ `Save requested` |
| B3 | FLAKY | 2 lần chạy, panel luôn "Podi is temporarily unavailable. Please try again." → không có thẻ `RUN WORKFLOW`. `shots/B3-1.png` cho thấy canvas Etsy POD pipeline chưa cấu hình (Product input "Choose batch", thiếu bước listing) nhưng cảnh báo chỉ tồn tại trên thẻ — thẻ chưa render | Cảnh báo mong đợi không xuất hiện vì model chết; ảnh chứng minh trạng thái canvas thật |
| C0 | FAIL | `psql -v ON_ERROR_STOP=1 -f seed-design-review.sql` → `ERROR: duplicate key value violates unique constraint "uq_ai_prompts_product_version"`, `DETAIL: Key (product_id, version_number)=(9fa8d5e9-d925-4c37-a9ea-f0068303080f, 1) already exists.`, exit code 3 | Transaction abort, không job mới nào được tạo. `progress` sau đó: `stage=designs_ready` (không phải `design_approval`), `batchJobId=ce0da62b-bc66-4626-946d-f85c7bc0af15`. Script không idempotent — lần seed trước đã tạo prompt version 1 cho các sản phẩm. Không sửa script seed (chỉ test) |
| C1 | FAIL | `launcher dot: 1` (đúng). Sau `click::Open Podi`, lần `nudge` 2 in `nudge bar: Designs are ready for the next step What now?` ≠ kỳ vọng `Designs of 3 products are waiting for your approval What now?`. Ảnh: `shots/C1-1.png` … `shots/C1-3.png` | Sai lệch do C0 không tạo được trạng thái `design_approval` — run hiện tại đang ở `designs_ready` |
| C2 | FLAKY | 401 lần 1 → login lại. 2 lần thử, đều `model_unavailable`, `ANSWER: ` rỗng | `get_run_progress` không được gọi; mặt khác trạng thái thật cũng không phải "3 designs đang chờ duyệt" |
| C3 | FLAKY | 2 lần thử, đều `model_unavailable`, không có `PENDING` `review_designs` | Bước `reject` và kiểm tra `waitingCount` không thực hiện được |
| C4 | FLAKY | Step 1 `api POST 200 /api/assistant/chat` nhưng panel: "Podi is temporarily unavailable…" → `click::Confirm` timeout 30s (không có thẻ xác nhận). `nudge`, `click::Continue to mock-ups`, `wait::20000` không chạy. `shots/C4-1.png` | Kỳ vọng về `api POST .../actions/.../confirm`, nudge bar "Designs are ready for the next step", `api PUT .../mockups`, `mockups/generate`, `job=<id>` đều không kiểm chứng được |
| C5 | FLAKY | 2 lần thử, đều `model_unavailable`, không có PENDING `review_mockups` | Không có ANSWER nên không thể xác nhận "không có mockup nào chờ duyệt" |
| C6 | FLAKY | Chạy lại C0 trước (đúng quy trình): vẫn `ERROR duplicate key … uq_ai_prompts_product_version`, exit 3. `click::What now?` → `api POST 200 /api/assistant/chat`; `wait::25000` xong. `shots/C6-2.png` cho thấy câu trả lời: **"Podi is temporarily unavailable. Please try again."** | Kỳ vọng 1 (có `api POST 200 /api/assistant/chat`) đạt; kỳ vọng 2 (ảnh có câu trả lời về việc duyệt design) KHÔNG đạt — model quá tải |
| D1 | FLAKY | 2 lần thử, đều `search_faq ok=True` rồi `model_unavailable` | Không có `PENDING create_batch` nào được tạo → không có `summary` để kiểm tra; nhánh reject không áp dụng |
| D2 | FLAKY | 2 lần thử, đều `model_unavailable`, không có `PENDING` `create_batch` | Batch `E2E Mugs` không được tạo; không thể `confirm`; không có `batchId`/`openPath` |
| D3 | FLAKY | Dùng `CONV cdd3e3fd-d346-458d-95a6-cfff19daf2e6` (CONV của D2). 2 lần thử, đều `model_unavailable` (lần 2 sau khi login lại do 401) | `PENDING` `add_batch_products` không xuất hiện; `result.added=2` và SQL `count(*)` không kiểm chứng được (batch không tồn tại) |
| D4 | FLAKY | `CONV cdd3e3fd-d346-458d-95a6-cfff19daf2e6`. Lần đầu `HTTP Error 401` → login lại → `model_unavailable` | `PENDING` `create_workflow` không xuất hiện; `progress <guid>` không chạy được |
| D5 | FLAKY | Step 1 `api POST 200` nhưng panel: "Podi is temporarily unavailable…" → `click::Confirm` timeout 30s; `click::Open workflow`, `wait::5000`, dòng `url:` cuối đều không có. `shots/D5-1.png` | Workflow `E2E Link Flow` không được tạo |
| E1 | PASS | `grep "Assistant model usage" be.log \| tail -20` cho 6 dòng: `9056 in, (null) cached, 48 out` · `9330 in, (null) cached, 49 out` · `9705 in, 7042 cached, 51 out` · `10002 in, 7677 cached, 20 out` · `9705 in, (null) cached, 51 out` · `10049 in, 7985 cached, 46 out`. 3 dòng có `cached > 0`: tỉ lệ 7042/9705 ≈ **72.5%**, 7677/10002 ≈ **76.7%**, 7985/10049 ≈ **79.5%** → trung bình ≈ **76.2%** (gộp: 22704/29756 ≈ **76.3%**). Trên toàn bộ 6 dòng: 22704/57847 ≈ 39.2% | Prompt cache hoạt động |
| E2 | PASS | `grep -E "fail:\|Unhandled\|Exception" be.log \| grep -v "Assistant model stream failed" \| tail -20` chỉ thấy: `fail: Microsoft.EntityFrameworkCore.Database.Connection[20004]` "An error occurred using the connection to database 'apcs_podi' on server 'tcp://localhost:5433'" (vài lần) và `info: APCS.Api.Middleware.GlobalExceptionMiddleware[0]` "Request was cancelled by the client." (nhiều lần). **Không có exception nào liên quan `Assistant`, `RunProgress` hay `Review`** (kiểm tra thêm trên toàn log: `grep -iE "Assistant\|RunProgress\|Review"` trên các dòng fail/Exception → 0 kết quả) | Các `warn:` về rate limit / stream failed của Gemini không nằm trong mẫu grep này; chi tiết ở mục FLAKY. DB connection errors và client-cancelled là nhiễu bình thường khi script abort giữa chừng |

Tổng kết: **PASS 5** (A1, A2, A3, E1, E2) · **FAIL 2** (C0, C1) · **FLAKY 18** (A4–A8, B1–B3, C2–C6, D1–D5) · **BLOCKED 0**.

Lưu ý: model thực tế trong log là `gemini-3.6-flash` (plan ghi `gemini-3.5-flash`) — ghi nhận, không ảnh hưởng kết quả test.

## Lỗi phát hiện

### C0 — Seed `design_approval` thất bại: duplicate key `uq_ai_prompts_product_version`
- Lệnh: `psql -h localhost -p 5433 -U postgres -d apcs_podi -v ON_ERROR_STOP=1 -At -f ~/fpt/.local-db/podi-e2e/seed-design-review.sql`
- Kỳ vọng: psql in ra job id kèm `completed`; `progress` có `stage=design_approval`, `state=waiting_for_user`, `waitingCount=3`, `batchJobId=<job id>`.
- Thực tế (dán output):
  ```
  BEGIN
  psql:/home/nhat/fpt/.local-db/podi-e2e/seed-design-review.sql:27: ERROR:  duplicate key value violates unique constraint "uq_ai_prompts_product_version"
  DETAIL:  Key (product_id, version_number)=(9fa8d5e9-d925-4c37-a9ea-f0068303080f, 1) already exists.
  ```
  exit code 3. Transaction abort → không có job mới; `progress` vẫn trả `stage=designs_ready`, `batchJobId=ce0da62b-bc66-4626-946d-f85c7bc0af15` (job `Funny Cats e2e` đã tồn tại từ trước). Chạy lại lần 2 (theo yêu cầu C6) cho kết quả y hệt.
- Nguyên nhân: `seed-design-review.sql` không idempotent — bảng `ai_prompts` đã có `version_number=1` cho các sản phẩm của batch `Funny Cats`. Không sửa script (chỉ test).

### C1 — Nudge bar hiển thị sai nội dung so với trạng thái chờ duyệt
- Lệnh: `SHOT_PREFIX=C1 OPEN_PODI=0 node ui/steps.cjs 789884d0-74d5-4a2a-94f0-5a1ebe6d9bb5 "nudge" "click::Open Podi" "nudge"`
- Kỳ vọng: `launcher dot: 1`; lần nudge thứ hai in `nudge bar: Designs of 3 products are waiting for your approval What now?`
- Thực tế (dán output):
  ```
  step 1: nudge → launcher dot: 1 · nudge bar: none
  step 2: click Open Podi → enabled: true
  step 3: nudge → launcher dot: 1 · nudge bar: Designs are ready for the next step What now?
  ```
- Ảnh: `shots/C1-1.png`, `shots/C1-2.png`, `shots/C1-3.png`
- Ghi chú: nội dung nudge bar **khớp với trạng thái thật** (`designs_ready`, không phải `design_approval` — vì C0 thất bại). Đây là hệ quả của C0, không nhất thiết là lỗi UI.

## FLAKY / BLOCKED

Tất cả FLAKY đều do **Gemini rate limit trên cả 2 API key** trong khung giờ test (`be.log`: `Assistant API key 0 is rate limited, switching to key 1` và ngược lại; `Assistant model stream failed with ClientError/ServerError on attempt 1-4`). Mỗi test đã được chờ 30–60s và chạy lại theo quy định trước khi ghi FLAKY. Không có test nào BLOCKED hoàn toàn (mọi test đều được thực thi và ghi nhận).

- A4 — "lưu workflow lại giúp mình": 3× `assistant.model_unavailable`; `ANSWER` rỗng.
- A5 — "lưu workflow …" (dirty): 3× `assistant.model_unavailable`.
- A6 — "chạy workflow Funny Cats Workflow giúp mình" (không mở canvas): progress ghi `stage=designs_ready`; chat 3× `model_unavailable` (luôn chết sau `search_faq ok=True`).
- A7 — "workflow Funny Cats Workflow chạy tới đâu rồi?": chat 3× `model_unavailable`; `get_run_progress` không được gọi, ANSWER rỗng.
- A8 — "thêm bước listing content … rồi chạy luôn": `model_unavailable` → 401 (cookie hết hạn) → login lại → `model_unavailable`.
- B1 — The Run card: chat POST 200 nhưng Podi báo unavailable; nút `Run workflow` không render (timeout 30s); fallback `click::Save and run` cũng timeout (nút không tồn tại; canvas chỉ có `Run`); bước `dialog`/`dialog-cancel` không đạt. Ảnh: `shots/B1-1.png`.
- B2 — Apply + Save flow: 2 lần chạy đều model unavailable → `Apply to canvas` không xuất hiện (timeout 30s). Ảnh: `shots/B2-1.png`.
- B3 — Warning card trên canvas chưa cấu hình: 2 lần chạy đều model unavailable → không có thẻ `RUN WORKFLOW`. Ảnh: `shots/B3-1.png` (canvas Etsy POD pipeline: Product input "Choose batch", thiếu bước listing/video).
- C2 — "run của mình tới đâu rồi?": 401 → login lại → 2× `model_unavailable`.
- C3 — "chỉ duyệt design của Hardworking Cat Tee thôi": 2× `model_unavailable`; không có PENDING `review_designs`, bước `reject` không chạy được.
- C4 — "duyệt hết design rồi tiếp tục sang mockup": chat 200 nhưng unavailable → `click::Confirm` timeout 30s; các bước `nudge`/`Continue to mock-ups`/`wait::20000` không chạy. Ảnh: `shots/C4-1.png`.
- C5 — "duyệt hết mockup giúp mình": 2× `model_unavailable`; không PENDING `review_mockups`.
- C6 — Chip "What now?": C0 chạy lại vẫn lỗi duplicate key; `click::What now?` → `api POST 200 /api/assistant/chat` nhưng ảnh `shots/C6-2.png` trả lời "Podi is temporarily unavailable. Please try again."
- D1 — "tạo batch mới tên 'E2E Socks'…": 2× `model_unavailable`; không PENDING `create_batch`.
- D2 — "tạo batch mới tên 'E2E Mugs'…": 2× `model_unavailable`; không PENDING; batch không được tạo.
- D3 — "thêm 2 sản phẩm … vào batch E2E Mugs" (CONV `cdd3e3fd-d346-458d-95a6-cfff19daf2e6`): 401 → login lại → 2× `model_unavailable`; không PENDING `add_batch_products`.
- D4 — "tạo workflow mới tên 'E2E Mug Flow'…" (cùng CONV): 401 → login lại → `model_unavailable`; không PENDING `create_workflow`.
- D5 — Nút "Open workflow" sau khi tạo: chat 200 nhưng unavailable → `click::Confirm` timeout 30s. Ảnh: `shots/D5-1.png`.

## Đề xuất (không thực hiện — chỉ test)

- Chờ Gemini hết rate limit rồi chạy lại toàn bộ nhóm A4–A8, B1–B3, C2–C6, D1–D5.
- `seed-design-review.sql` cần xử lý `ai_prompts` đã tồn tại (ví dụ `ON CONFLICT DO NOTHING` / dùng version kế tiếp) để C0 chạy được lặp lại — việc sửa nằm ngoài phạm vi test.
