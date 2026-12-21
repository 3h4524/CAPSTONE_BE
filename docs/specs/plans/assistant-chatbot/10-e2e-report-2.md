# 10 — E2E report round 2 (opencode, 2026-11-13)

Round 2: chạy lại **chỉ các case không PASS ở round 1** (A4–A8, B1–B3, C0–C6, D1–D5), đúng thứ tự trong `10-e2e-test-cases.md`. Không sửa code, không commit/push, không đọc `.env`. Seed `C0` đã được fix (idempotent) và `chat.py` tự đăng nhập lại khi 401 — không gặp 401 lần nào trong round này, không phải login thủ công.

Môi trường: BE `http://localhost:5291` (log `~/fpt/.local-db/podi-e2e/be.log`, model thực tế `gemini-3.5-flash-lite`), FE `http://localhost:3100`, DB local `apcs_podi` (docker `apcs-local-pg`, 5433). Tài khoản seller `seller.test@apcs.local`.

Trạng thái ban đầu khi round 2 bắt đầu: `progress 789884d0…` đã trả `stage=design_approval`, `state=waiting_for_user`, `waitingCount=3`, `batchJobId=1422d069-0478-413c-89e9-f89e3a30b1c1` (job chờ duyệt tồn tại từ trước round 2, `startedAt` 2026-11-12T18:17:24Z) — khác round 1 (`designs_ready`). Sau đó C0 tạo job mới `6a48b310-bcdc-4a3d-a97d-55bcf96c32cf`, C4 duyệt hết job này, C6 chạy lại C0 tạo job chờ duyệt mới `15cc87dc-d339-45a0-b0f5-5c6e3ea4b243` (để lại pending theo thiết kế của test).

| ID | Kết quả | Bằng chứng (output chính / ảnh) | Ghi chú |
|---|---|---|---|
| A4 | PASS | `tool save_workflow ok=False`; `TOOLS: save_workflow`; **không có CLIENT_ACTION**; `ANSWER: "Workflow của bạn hiện không có thay đổi nào chưa lưu. Mọi thứ đã được lưu rồi nhé!"` | `CONV b749a41f-87cf-4de8-b4c7-bdac2b1d45cc` |
| A5 | PASS | `CLIENT_ACTION {"kind":"save_workflow","payload":{"workflowId":"789884d0-…","workflowName":"Funny Cats Workflow"}}`; `tool save_workflow ok=True` | `CONV 985a490f-9fa4-415e-9a24-3da1e3c5e3f4` |
| A6 | PASS | `CLIENT_ACTION {"kind":"navigate","payload":{"path":"/workflows?id=789884d0-74d5-4a2a-94f0-5a1ebe6d9bb5","label":"Mở Workflow"}}`; **không có PENDING** `start_workflow_run`; `ANSWER: "Workflow này cần được mở trên màn hình chỉnh sửa để chạy. Hãy bấm nút bên dưới để mở nhé."` | `CONV e43e4c3f-bda7-4226-b135-87c8071bf46c` |
| A7 | PASS | `progress` trước chat: `stage=design_approval`, `state=waiting_for_user`, `done=3/3`, `waitingCount=3`, `batchJobId=1422d069-…`. Chat: `TOOLS: search_faq, list_workflows, get_run_progress`; `ANSWER: "…hiện đang ở bước duyệt thiết kế. Có 3 sản phẩm đang chờ bạn duyệt trước khi chuyển sang bước tạo mock-up…"` | Đúng giai đoạn thật, bằng lời, không lộ tên kỹ thuật. `CONV e54dc048-f077-4949-8ae3-8af5269cded4` |
| A8 | PASS | `CLIENT_ACTION {"kind":"run_workflow","payload":{…,"saveFirst":false,"warnings":["A listing-only workflow currently supports Product Input -> Listing Content."]}}`; không có `edit_workflow_canvas` CLIENT_ACTION; `ANSWER` rỗng → không mâu thuẫn | ANSWER rỗng là bất thường (không có chữ nào) nhưng kỳ vọng chỉ cấm mâu thuẫn; ghi nhận, không tính FAIL. `CONV 62298179-b50a-4ca5-9505-48aead56328e` |
| B1 | FAIL | Step 2 `click::Run workflow` → nút tìm thấy, `enabled: true`, `api PUT 204 …/client-actions/fcc97df5-…`, thẻ chuyển sang `Run requested`. Step 3 `dialog` in: `dialog: … RUN WORKFLOW Funny Cats Workflow Paid steps show their cost for you to confirm first. Run requested Designs of 3 products…` — **không có `Confirm the cost of this run`**. Step 4 `dialog-cancel`: `FAILED locator.click: Timeout 30000ms exceeded … waiting for getByRole('dialog').first().getByRole('button', { name: 'Cancel' })`, exit code 1 | Không có dòng `api POST …/api/batches/` hay `/start`; không có console error về zod/schema. Dialog chi phí KHÔNG mở khi bấm Run workflow trên thẻ. Ảnh: `shots/B1-1.png`…`B1-3.png` (B1-3 cho thấy thẻ "Run requested", cảnh báo listing-only). Chi tiết ở mục Lỗi phát hiện |
| B2 | PASS | `api PUT 200 /api/workflows/789884d0-74d5-4a2a-94f0-5a1ebe6d9bb5` (step 4); `shots/B2-4.png` cho thấy thẻ `SAVE WORKFLOW / Funny Cats Workflow / Save requested`; `url: http://localhost:3100/workflows?id=789884d0-…` | Apply: `Tone: Friendly → Professional`. Panel sau apply hiện `Tone: Professional → Professional` (đã áp dụng) |
| B3 | PASS | `SHOT_PREFIX=B3` trên canvas Etsy POD pipeline: thẻ `RUN WORKFLOW / Etsy POD pipeline` với cảnh báo vàng **"Product input: Choose the batch that feeds this workflow."** — khớp đúng vấn đề thật của canvas (Product input đang để "Choose batch", chưa chọn batch; canvas thiếu bước listing/video). `shots/B3-1.png` | Cảnh báo màu vàng, đúng nội dung |
| C0 | PASS | `psql -v ON_ERROR_STOP=1 -At -f seed-design-review.sql` → `BEGIN` / `INSERT 0 6` / `6a48b310-bcdc-4a3d-a97d-55bcf96c32cf\|completed` / `COMMIT`, exit 0. `progress`: `stage=design_approval`, `state=waiting_for_user`, `waitingCount=3`, `done=3/3`, `batchJobId=6a48b310-bcdc-4a3d-a97d-55bcf96c32cf` (khớp job id vừa in) | Seed fix hoạt động, idempotent (chạy lại ở C6 cũng OK) |
| C1 | PASS | `launcher dot: 1`; sau `click::Open Podi`, lần `nudge` thứ 2 in `nudge bar: Designs of 3 products are waiting for your approval What now?` (đúng nguyên văn kỳ vọng) | Ảnh: `shots/C1-1.png`…`C1-3.png` |
| C2 | PASS | `TOOLS: get_run_progress` (`ok=True`); `ANSWER: "Run hiện đang ở bước duyệt thiết kế. Có 3 sản phẩm đang chờ bạn phê duyệt thiết kế để tiếp tục tạo mockup.…"` | `CONV abef5c65-5a28-4ee7-888b-9b7267605ed2` |
| C3 | PASS | `PENDING {"toolName":"review_designs","title":"Approve designs of 1 product",…}`; `reject` in `{"status": "rejected", "message": "Cancelled: Approve designs of 1 product."}`; `progress` vẫn `waitingCount=3`, `stage=design_approval`, cùng `batchJobId=6a48b310-…` | PENDING id `d0a357e4-727b-4806-8439-c154a32b4812`. Lưu ý: tool call kèm theo `continue_run` CLIENT_ACTION / `tool continue_run ok=True` (nhánh "tiếp tục sau khi duyệt"), không ảnh hưởng kỳ vọng |
| C4 | PASS | `api POST 200 /api/assistant/actions/866b7823-fe74-4555-b48e-a5d543377548/confirm`; `nudge` sau Confirm: `nudge bar: Designs are ready for the next step What now?` (đúng, không cần chờ thêm); `click::Continue to mock-ups` → `api PUT 200 /api/batch-jobs/6a48b310-…/mockups` + `api POST 200 /api/batch-jobs/6a48b310-…/mockups/generate`; `url:` cuối = `http://localhost:3100/workflows?id=…&job=6a48b310-bcdc-4a3d-a97d-55bcf96c32cf` | Generate trả 200, không thấy lỗi ảnh template trong toasts (`toasts: []`). Panel cuối hiện `Approve designs of 3 products — Done … Designs updated: 3 approved, 3 rejected, 0 still to review.` (lạ: "3 rejected" dù user duyệt hết — ghi nhận nguyên văn). Ảnh: `shots/C4-1.png`…`C4-5.png` |
| C5 | PASS | **Không có PENDING** `review_mockups` (`tool review_mockups ok=False`, không in PENDING); `ANSWER: "Hiện tại không có mockup nào đang chờ duyệt trong luồng công việc này."` (kèm 1 câu "Sau đó bạn có thể bấm Tiếp tục…") | Đúng giai đoạn thật? Progress sau C4 trả `stage=designs_ready`, `state=waiting_for_user` — tức mockup chưa vào trạng thái chờ duyệt, ANSWER khớp. Lưu ý: Podi vẫn phát `CLIENT_ACTION continue_run` "Continue to mock-ups" (`stage=designs_ready`) dù C4 đã bấm Continue và generate trả 200 — ghi nhận |
| C6 | PASS | Chạy lại C0 trước (đúng quy trình): `15cc87dc-d339-45a0-b0f5-5c6e3ea4b243\|completed`, exit 0. `click::What now?` → `api POST 200 /api/assistant/chat`; `wait::25000`; `shots/C6-2.png` hiện câu trả lời của Podi: **"Designs of 3 products are waiting for your approval. You can review and approve or reject them to continue the run."** (kèm dòng user "What should I do next with the run of Funny Cats Workflow?" và `Checked the run`) | Cả 2 kỳ vọng đạt. Job `15cc87dc-…` để lại ở trạng thái chờ duyệt (đúng thiết kế của C6) |
| D1 | PASS | `PENDING {"toolName":"create_batch","title":"Create batch \"E2E Socks\"","summary":"Creates an empty batch (cat lovers).",…}` — `summary` **không chứa loại sản phẩm nào** (không `socks`, không loại nào ngoài `tshirt, hoodie, mug, poster, tote_bag, phone_case`). `reject` → `{"status": "rejected", "message": "Cancelled: Create batch \"E2E Socks\"."}` | Không có sản phẩm nào được tạo; batch E2E Socks không tồn tại |
| D2 | PASS | `PENDING {"toolName":"create_batch","title":"Create batch \"E2E Mugs\"","summary":"Creates an empty batch (funny dogs, mug)."…}`; `confirm` → `{"status": "executed", "result": {"batchId": "46d1a5ab-066e-4598-9431-29358265814e", "openPath": "/batches", "openLabel": "Open batches"}…}` | `CONV 58ccf759-e236-470b-9b9e-ce6de39f5cdb` (dùng chung cho D3, D4) |
| D3 | PASS | `PENDING {"toolName":"add_batch_products","title":"Add 2 products to \"E2E Mugs\"","summary":"Adds Funny Dog Coffee Mug, Sarcastic Dog Boss Mug."…}`; `confirm` → `result.added = 2`, `failed = 0`; SQL: `select count(*) from products where batch_id='46d1a5ab-066e-4598-9431-29358265814e' and deleted_at is null;` → **2** | |
| D4 | PASS | `PENDING {"toolName":"create_workflow","title":"Create workflow \"E2E Mug Flow\"",…}`; `confirm` → `result.openPath = "/workflows?id=7b455fc6-d7d9-46d1-a16c-b234895704b5"`; `progress 7b455fc6-…` → `stage=not_started`, `state=idle`, `batchJobId=null` | |
| D5 | PASS | `api POST 200 /api/assistant/actions/23d872a2-85c3-4ded-b679-0efa1ceab004/confirm`; `click::Open workflow` OK; `url:` cuối = `http://localhost:3100/workflows?id=a9233fbe-a023-4ae4-bdfc-e3cba555bdde` (dạng `/workflows?id=<guid>` đúng kỳ vọng) | Workflow `E2E Link Flow` đã được tạo thật trong DB local |

Tổng kết: **PASS 19** (A4–A8, B2, B3, C0–C6, D1–D5) · **FAIL 1** (B1) · **FLAKY 0** · **BLOCKED 0**.

Không gặp `model_unavailable` / rate limit trong round này; mọi chat call đều trả lời ngay (model `gemini-3.5-flash-lite`). Không gặp 401 (chat.py tự re-login nếu có).

## Lỗi phát hiện

### B1 — Thẻ "Run workflow" không mở dialog chi phí; "Run requested" thay vì confirm chi phí
- Lệnh: `SHOT_PREFIX=B1 node ui/steps.cjs 789884d0-74d5-4a2a-94f0-5a1ebe6d9bb5 "say::chạy workflow này" "click::Run workflow" "dialog" "dialog-cancel"`
- Kỳ vọng: dòng `dialog:` có `Confirm the cost of this run`; sau `dialog-cancel` không có `api POST …/api/batches/` hay `/start`; không có console error về zod/schema.
- Thực tế (dán output):
  ```
  step 1: say chạy workflow này
    api POST 200 /api/assistant/chat
    panel tail: … RUN WORKFLOW Funny Cats Workflow Paid steps show their cost for you to confirm first. Run workflow Dismiss Designs of 3 products are waiting for your approval What now?
  step 2: click Run workflow
    enabled: true
    api PUT 204 /api/assistant/messages/5b43aef7-…/client-actions/fcc97df5-0b66-4546-93e7-1c0f9b39a2
  step 3: dialog
    dialog: Podi chạy workflow này Prepared the run A listing-only workflow currently supports Product Input to Listing Content. Please adjust your workflow before running. RUN WORKFLOW Funny Cats Workflow Paid steps show their cost for you to confirm first. Run requested Designs of 3 products are waiting for your approval What now?
  step 4: dialog-cancel
  FAILED locator.click: Timeout 30000ms exceeded.
  Call log:
    - waiting for getByRole('dialog').first().getByRole('button', { name: 'Cancel' })
  Exited with code 1
  ```
- Ảnh: `shots/B1-1.png`, `shots/B1-2.png`, `shots/B1-3.png` (B1-3: thẻ `RUN WORKFLOW` hiện `Run requested`, cảnh báo listing-only màu vàng, không có dialog).
- Nhận xét: bấm `Run workflow` trên thẻ **không** mở cost dialog — thẻ chuyển thẳng sang trạng thái `Run requested` và client-action được đánh dấu done (`PUT 204`). Không có `api POST …/batches/` hay `/start`, và không có console error zod/schema. Nút top bar `Run` (mở dialog chi phí thật) không được test trong case này. Đây là hành vi khác kỳ vọng của test case, ghi FAIL theo luật "không tự sửa kỳ vọng".

## FLAKY / BLOCKED

Không có test nào FLAKY hay BLOCKED trong round 2.

## Ghi chú khác (không ảnh hưởng kết quả)

- A8: `ANSWER` rỗng — kỳ vọng chỉ cấm mâu thuẫn nên vẫn PASS, nhưng Podi không trả lời chữ nào sau khi phát `run_workflow`.
- C4: panel cuối hiện `Designs updated: 3 approved, 3 rejected, 0 still to review.` dù user nói "duyệt hết design" và cả 3 design được approve (`Approve designs of 3 products` → Done). Dán nguyên văn; không kết luận.
- C5: sau khi C4 đã bấm Continue và `mockups/generate` trả 200, `progress` vẫn trả `stage=designs_ready`, và chat "duyệt hết mockup" vẫn phát `CLIENT_ACTION continue_run` (`label: Continue to mock-ups`, `stage=designs_ready`). ANSWER vẫn đúng (không có mockup chờ duyệt) nên C5 PASS; ghi nhận để người review kiểm tra luồng trạng thái mockup.
- D5: workflow `E2E Link Flow` (`a9233fbe-a023-4ae4-bdfc-e3cba555bdde`) và D4 `E2E Mug Flow` (`7b455fc6-…`), D3 batch `E2E Mugs` (`46d1a5ab-…`) đều được tạo thật trong DB local `apcs_podi` — đúng thiết kế của test, không dọn dẹp (chỉ test).
- C6 để lại job `15cc87dc-d339-45a0-b0f5-5c6e3ea4b243` ở trạng thái chờ duyệt (đúng thiết kế của case).
- Lưu ý môi trường: round 1 ghi nhận model log `gemini-3.6-flash`; round 2 log cho `gemini-3.5-flash-lite` (khớp plan). Model trong case file ghi `gemini-3.5-flash-lite` — khớp.
- Không re-run E1/E2 (đã PASS ở round 1, ngoài phạm vi round 2). Kiểm tra nhanh `grep -E "fail:|Unhandled|Exception" be.log | grep -v "Assistant model stream failed"` không thấy exception liên quan `Assistant`/`RunProgress`/`Review`.
