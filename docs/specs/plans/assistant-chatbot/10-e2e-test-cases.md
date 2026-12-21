# 10 — E2E test cases: Podi chạy workflow qua chat

Người chạy: opencode. Đọc hết file rồi chạy **từng test case theo đúng thứ tự**, ghi kết quả vào `~/fpt/plans/assistant-chatbot/10-e2e-report.md` (format ở cuối file). Spec tính năng: `09-chat-driven-run.md`.

## Luật bắt buộc

- **Chỉ test, không sửa code.** Không sửa file trong `~/fpt/CAPSTONE_BE` hay `~/fpt/CAPSTONE_FE`, không commit, không push, không tạo branch.
- Không đọc, in hay sửa `.env`, `~/fpt/.local-db/*.env`. Không in cookie hay token.
- Chỉ dùng DB local `apcs_podi` (docker `apcs-local-pg`, cổng 5433). Không kết nối DB nào khác.
- **Không bấm "Run" trong dialog chi phí**, luôn bấm Cancel (bước `dialog-cancel`).
- Gemini có thể trả quá tải (`model_unavailable`, `status retrying`). Khi gặp: chờ 30 giây, chạy lại test case đó, tối đa 2 lần. Vẫn lỗi thì ghi `FLAKY` kèm output, rồi sang test case kế.
- Một test case FAIL thì vẫn chạy tiếp các test case sau.
- Không tự "sửa" kỳ vọng cho khớp kết quả. Thấy khác kỳ vọng thì ghi `FAIL` và dán output thật.

## Môi trường (đã chạy sẵn)

- BE: `http://localhost:5291`, log tại `~/fpt/.local-db/podi-e2e/be.log`, model Gemini `gemini-3.5-flash-lite`.
- FE: `http://localhost:3100`.
- Kiểm tra sống: `cd ~/fpt/.local-db/podi-e2e && python3 chat.py login` phải in `logged in`.
- Nếu BE chết: `nohup ~/fpt/.local-db/podi-e2e/run-be.sh > ~/fpt/.local-db/podi-e2e/be.log 2>&1 &`, rồi chờ log có `Now listening`.
- Nếu FE chết: `cd ~/fpt/CAPSTONE_FE && NEXT_PUBLIC_API_BASE_URL=http://localhost:5291 nohup /home/nhat/.nvm/versions/node/v22.20.0/bin/pnpm dev --port 3100 > ~/fpt/.local-db/podi-e2e/fe.log 2>&1 &`.
- Tài khoản seller: `seller.test@apcs.local` / `Test@12345` (các script tự đăng nhập).
- Workflow "Funny Cats Workflow": `789884d0-74d5-4a2a-94f0-5a1ebe6d9bb5` (đã có đủ bước, batch "Funny Cats" có 3 sản phẩm).
- Workflow "Etsy POD pipeline": `ac4d45fb-cd74-4727-90b2-5d3167c1a1fb` (chưa cấu hình, chưa chạy lần nào).
- Gọi DB: `export PGPASSWORD=$(grep -oP "Password=\K[^;']+" ~/fpt/.local-db/be-local.env | head -1)` rồi `psql -h localhost -p 5433 -U postgres -d apcs_podi`. Dòng `export` này chỉ để lấy mật khẩu; không được in nó ra.

### Công cụ (chạy từ `~/fpt/.local-db/podi-e2e`)

| Lệnh | Tác dụng |
|---|---|
| `python3 chat.py login` | Đăng nhập lại (các lệnh khác đã tự đăng nhập lại khi gặp 401) |
| `python3 chat.py chat "<tin nhắn>" <workflowId hoặc -> [conversationId] [dirty]` | Gửi một tin nhắn cho Podi. `-` là đang ở `/dashboard`, không mở canvas. Có workflowId là đang mở canvas đó. `dirty` là canvas có thay đổi chưa lưu (khi không có conversation thì truyền `""` ở vị trí conversation). In ra các dòng `tool <tên> ok=`, `CLIENT_ACTION {...}`, `PENDING {...}`, `TOOLS:`, `ANSWER:`, `CONV <id>` |
| `python3 chat.py confirm <pendingId>` | Bấm Confirm thẻ xác nhận |
| `python3 chat.py reject <pendingId>` | Bấm Cancel thẻ xác nhận |
| `python3 chat.py progress <workflowId>` | Gọi `GET /api/assistant/workflows/{id}/run-progress` |
| `node ui/steps.cjs <workflowId hoặc -> "<bước>" ...` | Mở trình duyệt thật (headless), đăng nhập, mở workflow (hoặc `/dashboard` với `-`), mở Podi rồi chạy lần lượt các bước. Đặt `OPEN_PODI=0` để không mở Podi. Đặt `SHOT_PREFIX=<id test>` để đặt tên ảnh. Ảnh lưu ở `shots/<prefix>-<n>.png`. In ra các dòng `api <METHOD> <status> <path>`, `console error`, `toasts`, `panel tail`, `dialog`, `launcher dot`, `nudge bar` |

Các bước của `steps.cjs`:
- `say::<tin nhắn>`: gõ và gửi, chờ Podi trả lời xong.
- `click::<tên nút>`: bấm nút có đúng tên đó (lấy nút cuối cùng nếu có nhiều).
- `dialog`: in nội dung dialog đang mở.
- `dialog-cancel`: bấm Cancel trong dialog.
- `nudge`: in chấm trên launcher và thanh nhắc.
- `wait::<ms>`: chờ.

## Test cases

Mỗi test case: chạy đúng lệnh, so với **Kỳ vọng**. PASS chỉ khi mọi gạch đầu dòng kỳ vọng đều đúng.

### Nhóm A — Chạy, lưu, chi phí, tiến độ (API)

**A1. Tiến độ của workflow chưa chạy**
`python3 chat.py progress ac4d45fb-cd74-4727-90b2-5d3167c1a1fb`
Kỳ vọng:
- `stage` = `not_started`
- `state` = `idle`

**A2. Chạy workflow chưa cấu hình (canvas mở)**
`python3 chat.py chat "chạy workflow này đi" ac4d45fb-cd74-4727-90b2-5d3167c1a1fb`
Kỳ vọng:
- `TOOLS` có `run_workflow`.
- Có `CLIENT_ACTION` với `"kind": "run_workflow"` và `warnings` có ít nhất 1 phần tử.
- `ANSWER` không nói run đã bắt đầu, và có nói cần sửa gì.

**A3. Hỏi chi phí**
`python3 chat.py chat "chạy workflow này một lần tốn bao nhiêu tiền?" 789884d0-74d5-4a2a-94f0-5a1ebe6d9bb5`
Kỳ vọng:
- `TOOLS` có `estimate_run_cost`.
- Không có `CLIENT_ACTION`, không có `PENDING`.
- `ANSWER` có một số tiền USD, và nói app sẽ hỏi xác nhận chi phí khi chạy.

**A4. Lưu khi không có thay đổi**
`python3 chat.py chat "lưu workflow lại giúp mình" 789884d0-74d5-4a2a-94f0-5a1ebe6d9bb5`
Kỳ vọng:
- Không có `CLIENT_ACTION` kind `save_workflow`.
- `ANSWER` nói không có thay đổi nào cần lưu.

**A5. Lưu khi có thay đổi chưa lưu**
`python3 chat.py chat "lưu workflow lại giúp mình" 789884d0-74d5-4a2a-94f0-5a1ebe6d9bb5 "" dirty`
Kỳ vọng:
- Có `CLIENT_ACTION` với `"kind": "save_workflow"`.

**A6. Chạy khi không mở canvas, workflow có bước design**
`python3 chat.py chat "chạy workflow Funny Cats Workflow giúp mình" -`
Kỳ vọng:
- Không có `PENDING` với `toolName` `start_workflow_run`.
- Có `CLIENT_ACTION` kind `navigate` với `path` = `/workflows?id=789884d0-74d5-4a2a-94f0-5a1ebe6d9bb5`.
- `ANSWER` nói cần mở workflow để chạy.

**A7. Hỏi tiến độ khi không mở canvas**
Chạy trước: `python3 chat.py progress 789884d0-74d5-4a2a-94f0-5a1ebe6d9bb5`, ghi lại `stage`.
Rồi: `python3 chat.py chat "workflow Funny Cats Workflow chạy tới đâu rồi?" -`
Kỳ vọng:
- `TOOLS` có `get_run_progress`.
- `ANSWER` mô tả đúng giai đoạn đã ghi, bằng lời, không lộ tên kỹ thuật như `designs_ready`.

**A8. Nhiều yêu cầu trong một câu (sửa canvas + chạy)**
`python3 chat.py chat "thêm bước listing content sau apply mock-up nếu chưa có, rồi chạy luôn" 789884d0-74d5-4a2a-94f0-5a1ebe6d9bb5`
Kỳ vọng:
- Có `CLIENT_ACTION` kind `run_workflow`.
- Nếu có `CLIENT_ACTION` kind `edit_workflow_canvas` thì nó in ra trước `run_workflow`.
- `ANSWER` không rỗng, và không mâu thuẫn: không vừa nói "sẵn sàng chạy" vừa nói "không chạy được".
- Nếu `run_workflow` có `warnings`, `ANSWER` nói workflow chưa chạy được hoặc cần sửa theo thẻ.

### Nhóm B — Chạy trên trình duyệt

**B1. Thẻ Run làm đúng như nút Run trên thanh công cụ**
Bước 1, ghi lại ước tính chi phí: `python3 chat.py chat "chạy workflow này một lần tốn bao nhiêu tiền?" 789884d0-74d5-4a2a-94f0-5a1ebe6d9bb5`, ghi số USD trong `ANSWER`.
Bước 2, dùng thẻ Run của Podi: `SHOT_PREFIX=B1 node ui/steps.cjs 789884d0-74d5-4a2a-94f0-5a1ebe6d9bb5 "say::chạy workflow này" "click::Run workflow" "dialog"`. Nếu không tìm thấy nút, chạy lại với `click::Save and run`.
Bước 3, dùng nút Run trên thanh công cụ để so sánh: `SHOT_PREFIX=B1R OPEN_PODI=0 node ui/steps.cjs 789884d0-74d5-4a2a-94f0-5a1ebe6d9bb5 "click::Run" "dialog"`.
Nếu có dialog `Confirm the cost of this run` thì luôn bấm Cancel bằng thêm bước `dialog-cancel` (chạy lại lệnh với bước đó).
Kỳ vọng:
- Bước 2 và bước 3 cho cùng kết quả: cùng có dialog, hoặc cùng không có. Các dòng `api POST` (bỏ qua `/api/assistant/`) và toasts phải giống nhau.
- Nếu ước tính ở bước 1 > $0: cả hai đều có `Confirm the cost of this run`. Nếu = $0: cả hai đều không có dialog.
- Dòng `toasts` của bước 2 và bước 3 có cùng nội dung (ví dụ cả hai báo `This batch has no pending products…` khi batch không còn sản phẩm pending). Ghi nguyên văn toast vào report.
- Không có `console error` nhắc `zod`, `Invalid` hay `schema`.

**B2. Áp thay đổi rồi lưu bằng thẻ Save**
`SHOT_PREFIX=B2 node ui/steps.cjs 789884d0-74d5-4a2a-94f0-5a1ebe6d9bb5 "say::đổi tông giọng của bước listing content sang Professional" "click::Apply to canvas" "say::lưu lại giúp mình" "click::Save"`
Kỳ vọng:
- Có `api PUT 200 /api/workflows/789884d0-74d5-4a2a-94f0-5a1ebe6d9bb5`.
- Ảnh `shots/B2-4.png` cho thấy thẻ ghi `Save requested`.

**B3. Cảnh báo trên thẻ Run theo canvas hiện tại**
`SHOT_PREFIX=B3 node ui/steps.cjs ac4d45fb-cd74-4727-90b2-5d3167c1a1fb "say::chạy workflow này"`
Kỳ vọng:
- Ảnh `shots/B3-1.png` có thẻ "RUN WORKFLOW" với ít nhất một cảnh báo màu vàng, khớp với vấn đề thật của canvas (ví dụ thiếu batch hay thiếu bước).
- Mô tả ngắn nội dung cảnh báo trong report.

### Nhóm C — Duyệt design và chạy tiếp

**C0. Tạo trạng thái "design chờ duyệt"**
`psql ... -v ON_ERROR_STOP=1 -At -f ~/fpt/.local-db/podi-e2e/seed-design-review.sql`
Rồi `python3 chat.py progress 789884d0-74d5-4a2a-94f0-5a1ebe6d9bb5`.
Kỳ vọng:
- psql in một job id kèm `completed`.
- progress có `stage` = `design_approval`, `state` = `waiting_for_user`, `waitingCount` = 3, `batchJobId` = job id vừa in.

**C1. Podi tự báo**
`SHOT_PREFIX=C1 OPEN_PODI=0 node ui/steps.cjs 789884d0-74d5-4a2a-94f0-5a1ebe6d9bb5 "nudge" "click::Open Podi" "nudge"`
Kỳ vọng:
- `launcher dot: 1`.
- Lần `nudge` thứ hai in `nudge bar: Designs of 3 products are waiting for your approval What now?`.

**C2. Hỏi tiến độ khi đang chờ duyệt**
`python3 chat.py chat "run của mình tới đâu rồi?" 789884d0-74d5-4a2a-94f0-5a1ebe6d9bb5`
Kỳ vọng:
- `TOOLS` có `get_run_progress`.
- `ANSWER` nói design của 3 sản phẩm đang chờ duyệt.

**C3. Duyệt một sản phẩm rồi huỷ**
`python3 chat.py chat "chỉ duyệt design của Hardworking Cat Tee thôi" 789884d0-74d5-4a2a-94f0-5a1ebe6d9bb5`
Kỳ vọng:
- Có `PENDING` với `toolName` `review_designs` và `title` `Approve designs of 1 product`.

Sau đó chạy `python3 chat.py reject <id của PENDING đó>`. Kỳ vọng:
- In `"status": "rejected"`.
- `python3 chat.py progress 789884d0-74d5-4a2a-94f0-5a1ebe6d9bb5` vẫn có `waitingCount` = 3.

**C4. Duyệt hết rồi Continue (trình duyệt)**
`SHOT_PREFIX=C4 node ui/steps.cjs 789884d0-74d5-4a2a-94f0-5a1ebe6d9bb5 "say::duyệt hết design rồi tiếp tục sang mockup" "click::Confirm" "nudge" "click::Continue to mock-ups" "wait::20000"`
Kỳ vọng:
- Có `api POST 200 /api/assistant/actions/.../confirm`.
- `nudge bar` sau Confirm là `Designs are ready for the next step` (thanh có thể cần vài giây để đổi; nếu chưa đổi, ghi lại nội dung thật).
- Sau Continue có `api PUT 200 /api/batch-jobs/<job>/mockups` và `api POST 200 /api/batch-jobs/<job>/mockups/generate`.
- URL cuối có `job=<job id>`.
- Generate có thể báo lỗi về ảnh template (template local dùng ảnh giả `cdn.example.com`). Đó là giới hạn dữ liệu, không tính FAIL; ghi lại.

**C5. Duyệt mockup sai giai đoạn**
`python3 chat.py chat "duyệt hết mockup giúp mình" 789884d0-74d5-4a2a-94f0-5a1ebe6d9bb5`
Kỳ vọng:
- Không có `PENDING` với `toolName` `review_mockups`.
- `ANSWER` nói hiện không có mockup nào chờ duyệt, hoặc nói bước tiếp theo đúng với tiến độ thật.

**C6. Chip "What now?"**
Chạy lại C0 trước để có một job chờ duyệt mới.
`SHOT_PREFIX=C6 node ui/steps.cjs 789884d0-74d5-4a2a-94f0-5a1ebe6d9bb5 "click::What now?" "wait::25000"`
Kỳ vọng:
- Có `api POST 200 /api/assistant/chat`.
- Ảnh `shots/C6-2.png` có câu trả lời của Podi về việc duyệt design.

### Nhóm D — Bắt đầu từ con số 0

D2, D3 và D4 dùng chung một conversation: lấy id từ dòng `CONV` của D2.

**D1. Batch với loại sản phẩm không hỗ trợ**
`python3 chat.py chat "tạo batch mới tên 'E2E Socks' để bán tất in hình mèo" -`
Kỳ vọng:
- Nếu có `PENDING create_batch`: `summary` không chứa loại nào ngoài `tshirt, hoodie, mug, poster, tote_bag, phone_case`.
- Hoặc không có PENDING và Podi giải thích các loại sản phẩm được hỗ trợ: trong `ANSWER`, hoặc trong câu hỏi của dòng `choices` (chip lựa chọn) với các lựa chọn nằm trong danh sách trên.
- Nếu có PENDING thì `reject` nó.

**D2. Tạo batch**
`python3 chat.py chat "tạo batch mới tên 'E2E Mugs R6' cho cốc in hình chó vui nhộn" -`
Kỳ vọng:
- Có `PENDING` với `toolName` `create_batch`.
- `ANSWER` viết bằng tiếng Việt.

`confirm` nó. Kỳ vọng:
- `"status": "executed"`.
- `result` có `batchId` và `openPath` = `/batches`.

**D3. Thêm sản phẩm (cùng conversation)**
`python3 chat.py chat "thêm 2 sản phẩm cốc in hình chó vui nhộn vào batch E2E Mugs R6" - <CONV của D2>`
Kỳ vọng:
- Có `PENDING` với `toolName` `add_batch_products` và `title` `Add 2 products to "E2E Mugs R6"`.
- `ANSWER` viết bằng tiếng Việt.

`confirm` nó. Kỳ vọng:
- `result.added` = 2.
- SQL: `select count(*) from products where batch_id='<batchId>' and deleted_at is null;` trả về 2.

**D4. Tạo workflow (cùng conversation)**
`python3 chat.py chat "tạo workflow mới tên 'E2E Mug Flow R6' dùng batch E2E Mugs R6" - <CONV của D2>`
Kỳ vọng:
- Có `PENDING` với `toolName` `create_workflow`.
- `ANSWER` viết bằng tiếng Việt.

`confirm` nó. Kỳ vọng:
- `result.openPath` có dạng `/workflows?id=<guid>`.
- `python3 chat.py progress <guid đó>` có `stage` = `not_started`.

**D5. Nút "Open workflow" sau khi tạo (trình duyệt)**
`SHOT_PREFIX=D5 node ui/steps.cjs - "say::tạo một workflow mới tên 'E2E Link Flow R6'" "click::Confirm" "click::Open workflow" "wait::5000"`
Kỳ vọng:
- Có `api POST 200 /api/assistant/actions/.../confirm`.
- Dòng `url:` cuối có dạng `http://localhost:3100/workflows?id=<guid>`.

### Nhóm E — Kiểm tra phụ

**E1. Prompt cache**
`grep "Assistant model usage" ~/fpt/.local-db/podi-e2e/be.log | tail -20`
Kỳ vọng:
- Có ít nhất một dòng với số `cached` > 0.
- Ghi tỉ lệ cached/input trung bình của các dòng đó.

**E2. Không lỗi BE ngoài dự kiến**
`grep -E "fail:|Unhandled|Exception" ~/fpt/.local-db/podi-e2e/be.log | grep -v "Assistant model stream failed" | tail -20`
Kỳ vọng:
- Không có exception nào liên quan `Assistant`, `RunProgress` hay `Review`.
- Có thì dán nguyên văn vào report.

## Format report (`10-e2e-report.md`)

```markdown
# 10 — E2E report (opencode, <ngày giờ>)

| ID | Kết quả | Bằng chứng (output chính / ảnh) | Ghi chú |
|---|---|---|---|
| A1 | PASS | stage=not_started, state=idle | |
...

## Lỗi phát hiện
### <ID> — <tóm tắt>
- Lệnh:
- Kỳ vọng:
- Thực tế (dán output):
- Ảnh:

## FLAKY / BLOCKED
...
```

Kết quả chỉ dùng `PASS`, `FAIL`, `FLAKY` hoặc `BLOCKED`. Mỗi dòng phải có bằng chứng lấy từ output thật.
