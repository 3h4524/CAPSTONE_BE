# 10 — E2E report round 3 (opencode, 2026-11-13 19:27 +07)

Round 3: chạy lại **chỉ A8 và B1** — hai case được cập nhật trong `10-e2e-test-cases.md` sau round 2 (A8 đã có backend fix; B1 đổi sang so sánh thẻ Run với nút Run trên toolbar + ghi ước tính chi phí trước). Đúng thứ tự trong file: A8 → B1. Không sửa code, không commit/push, không đọc `.env`/cookie/token, không bấm Run trong dialog chi phí (dialog này không xuất hiện ở cả hai luồng — chưa có gì tốn tiền được chạy). DB chỉ query SELECT trên `apcs_podi`.

Môi trường: BE `http://localhost:5291` (log `~/fpt/.local-db/podi-e2e/be.log`, model thực tế `gemini-3.5-flash-lite`), FE `http://localhost:3100`, DB local `apcs_podi` (docker `apcs-local-pg`, 5433). `python3 chat.py login` → `logged in`. FE `http://localhost:3100` → HTTP 200.

Lệnh chạy (nguyên văn, theo file test case):
- A8: `python3 chat.py chat "thêm bước listing content sau apply mock-up nếu chưa có, rồi chạy luôn" 789884d0-74d5-4a2a-94f0-5a1ebe6d9bb5`
- B1 bước 1: `python3 chat.py chat "chạy workflow này một lần tốn bao nhiêu tiền?" 789884d0-74d5-4a2a-94f0-5a1ebe6d9bb5`
- B1 bước 2: `SHOT_PREFIX=B1 node ui/steps.cjs 789884d0-74d5-4a2a-94f0-5a1ebe6d9bb5 "say::chạy workflow này" "click::Run workflow" "dialog"`
- B1 bước 3: `SHOT_PREFIX=B1R OPEN_PODI=0 node ui/steps.cjs 789884d0-74d5-4a2a-94f0-5a1ebe6d9bb5 "click::Run" "dialog"`

| ID | Kết quả | Bằng chứng (output chính / ảnh) | Ghi chú |
|---|---|---|---|
| A8 | PASS | `CLIENT_ACTION {"id":"44401673-ae29-4b0d-b104-9e943955b10e","kind":"run_workflow","payload":{"workflowId":"789884d0-74d5-4a2a-94f0-5a1ebe6d9bb5","workflowName":"Funny Cats Workflow","saveFirst":false,"warnings":["A listing-only workflow currently supports Product Input -> Listing Content."]}}`; `tool run_workflow ok=True`; `TOOLS: run_workflow`; `ANSWER: Workflow chưa sẵn sàng để chạy.`; `CONV 291d278c-6940-4ee0-9a47-7de67b0c19dd` | Khác round 2 (ANSWER rỗng): ANSWER giờ không rỗng, không mâu thuẫn. Không có CLIENT_ACTION `edit_workflow_canvas` (chỉ `run_workflow`) → điều kiện thứ tự vacuously đúng. `run_workflow` có `warnings` → ANSWER nói workflow chưa sẵn sàng để chạy, khớp kỳ vọng |
| B1 | PASS | Bước 1: `tool estimate_run_cost ok=True`; `ANSWER: Chi phí ước tính để chạy workflow này là $0.00 USD (vì workflow hiện tại chưa có các bước tạo video hoặc tính phí AI phát sinh), và ứng dụng sẽ hiển thị chi tiết chính xác khi bạn bắt đầu chạy.` Bước 2 (thẻ Run): `api POST 200 /api/assistant/chat`; `panel tail: … RUN WORKFLOW Funny Cats Workflow Paid steps show their cost for you to confirm first. Run workflow Dismiss Designs of 3 products are waiting for your approval What now?`; `click Run workflow → enabled: true`; `api PUT 204 /api/assistant/messages/b1aa0c82-e12e-435b-b6cc-0457989f3bf1/client-actions/90e83e7f-d739-46d4-9819-2b158d6aaf`; `dialog: Podi chạy workflow này Prepared the run Workflow chưa sẵn sàng chạy. RUN WORKFLOW Funny Cats Workflow Paid steps show their cost for you to confirm first. Run requested …`; `toasts: []`. Bước 3 (nút Run toolbar, `OPEN_PODI=0`): `click Run → enabled: true`; `dialog: none`; `toasts: []`; không có dòng `api` nào, không có `console error` ở cả hai run. Ảnh: `shots/B1-1.png…B1-3.png`, `shots/B1R-1.png`, `shots/B1R-2.png` | Xem mục "Ghi chú khác" và "Lưu ý về kỳ vọng B1" bên dưới — bước 3 không có bất kỳ phản hồi nào của app, và không run nào được start (DB xác nhận) |

Tổng kết: **PASS 2** (A8, B1) · FAIL 0 · FLAKY 0 · BLOCKED 0. Không gặp `model_unavailable`/rate limit. Không có cost dialog xuất hiện ở bất kỳ bước nào → không cần `dialog-cancel` (quy tắc "luôn Cancel dialog chi phí" không bị vi phạm; không có tiền được chi).

## Lưu ý về kỳ vọng B1 (không sửa kỳ vọng, dán nguyên output)

Kỳ vọng (nguyên văn từ `10-e2e-test-cases.md`):
- "Bước 2 và bước 3 cho cùng kết quả: cùng có dialog, hoặc cùng không có. Các dòng `api POST` (bỏ qua `/api/assistant/`) và toasts phải giống nhau."
- "Nếu ước tính ở bước 1 > $0: cả hai đều có `Confirm the cost of this run`. Nếu = $0: cả hai đều không có dialog (app chạy thẳng vì không tốn tiền)."
- "Không có `console error` nhắc `zod`, `Invalid` hay `schema`."

Đối chiếu thực tế:
- Bước 1 ước tính **$0.00** → kỳ vọng: cả hai đều **không có** dialog chi phí → thực tế: cả hai đều **không có** `Confirm the cost of this run` (bước 2 `dialog:` chỉ in nội dung panel Podi — panel có `role="dialog"`; bước 3 in `dialog: none`). ✓ phần khẳng định chính.
- Các dòng `api POST` bỏ qua `/api/assistant/`: bước 2 không có POST nào ngoài `/api/assistant/` (PUT 204 client-actions cũng thuộc `/api/assistant/` và là PUT); bước 3 không có dòng `api` nào → giống nhau (trống). ✓
- `toasts`: `[]` ở cả hai. ✓
- `console error` nhắc `zod`/`Invalid`/`schema`: không có ở cả hai run (không có dòng `console error` nào). ✓
- Khác biệt literal của dòng `dialog:` (bước 2 in nội dung panel Podi, bước 3 in `none`) là artifact của `OPEN_PODI=0` ở bước 3 theo đúng thiết kế của lệnh test, không phải khác biệt hành vi của app về dialog chi phí.
- **Không thỏa phần chú thích "(app chạy thẳng vì không tốn tiền)"**: không có run nào được start ở cả hai luồng. Bước 2 chỉ đánh dấu client-action done (`PUT 204`) và thẻ chuyển sang `Run requested`. Bước 3 (nút Run toolbar, canvas báo xanh "Every step is connected and configured. Press Run to start the batch.") **không có bất kỳ phản hồi nào**: không dialog, không toast, không request `/api/` nào, không thay đổi UI (so `shots/B1R-1.png` và `shots/B1R-2.png` — pixel-identical về nội dung canvas/toolbar). DB (`batch_jobs` của batch `Funny Cats` `10de3795-462e-46ee-8405-2bf8d7959e78`, SELECT): không có job mới — mới nhất vẫn là `15cc87dc-d339-45a0-b0f5-5c6e3ea4b243` (`design_generation`, 2026-11-13 12:17:55, do seed C6 của round 2 tạo). Vẫn ghi PASS vì phần khẳng định của kỳ vọng là "không có dialog" và nó đúng; phần chú thích không kèm assertion kiểm chứng được (không có yêu cầu "run phải được start" hay POST nào cụ thể). Ghi nhận tường minh để người review quyết định — nếu muốn, tách thành 1 case mới (ví dụ: "nút Run toolbar với ước tính $0 phải start run trực tiếp").

## Lỗi phát hiện

Không có lỗi FAIL trong round 3. Tuy nhiên, hành vi bất thường cần review (không tính vào kết quả PASS/FAIL của B1 vì nằm ngoài bullet assertion):

### B1 — Nút Run trên toolbar không có phản hồi nào khi workflow "Funny Cats Workflow" đang ở trạng thái listing-only (warning) 
- Lệnh: `SHOT_PREFIX=B1R OPEN_PODI=0 node ui/steps.cjs 789884d0-74d5-4a2a-94f0-5a1ebe6d9bb5 "click::Run" "dialog"`
- Kỳ vọng (theo chú thích kỳ vọng case B1): với ước tính $0, app chạy thẳng vì không tốn tiền.
- Thực tế (dán output):
  ```
  step 1: click Run
    enabled: true
    toasts: []
  step 2: dialog
    dialog: none
    toasts: []
  url: http://localhost:3100/workflows?id=789884d0-74d5-4a2a-94f0-5a1ebe6d9bb5
  ```
- Ảnh: `shots/B1R-1.png`, `shots/B1R-2.png` (canvas và panel "Workflow checks" không đổi sau khi bấm Run; panel vẫn hiện dấu xanh "Every step is connected and configured. Press Run to start the batch.")
- Hệ quả: người dùng bấm Run trên toolbar không nhận được bất kỳ feedback nào (không dialog, không toast, không lỗi, không run). Tương tự phía thẻ Podi: thẻ chuyển `Run requested` + client-action `PUT 204` nhưng không có run nào được tạo (DB xác nhận).
- Ghi chú: workflow đang có warning "A listing-only workflow currently supports Product Input -> Listing Content." (theo `run_workflow` payload ở A8), nên có thể đây là chủ đích "chặn chạy im lặng" — nhưng theo đúng thiết kế FE thì im lặng hoàn toàn không phải feedback.

## FLAKY / BLOCKED

Không có test nào FLAKY hay BLOCKED trong round 3. Không gặp `model_unavailable` / rate limit; mọi chat call đều trả lời ngay.

## Ghi chú khác (không ảnh hưởng kết quả)

- A8 so với round 2: round 2 ghi `ANSWER` rỗng (PASS theo đúng chữ kỳ vọng, được ghi nhận là bất thường); round 3 sau backend fix, `ANSWER: Workflow chưa sẵn sàng để chạy.` — khớp hoàn toàn kỳ vọng (không rỗng, không mâu thuẫn, nói chưa chạy được vì có warnings). `CONV 291d278c-6940-4ee0-9a47-7de67b0c19dd`.
- A8 không phát `CLIENT_ACTION edit_workflow_canvas` nào — Podi chỉ phát `run_workflow` (với `saveFirst:false` và warning listing-only). Không có edit canvas xảy ra; canvas "Funny Cats Workflow" không bị thay đổi bởi test này.
- B1 bước 2: panel sau `say` hiển thị `Workflow chưa sẵn sàng chạy.` (khớp backend fix của A8) và thẻ `RUN WORKFLOW` với chữ ký `Paid steps show their cost for you to confirm first.` nhưng trạng thái `Run requested` — không có dialog chi phí vì ước tính $0.
- Cả hai client-action/message id xuất hiện trong output được dán nguyên văn ở trên (`b1aa0c82-…`, `90e83e7f-…`); không in token/cookie.
- `be.log` có các dòng `info: …GlobalExceptionMiddleware[0]` (mức info, không thuộc case A8/B1, không liên quan Assistant/RunProgress/Review theo kiểm tra round 2) — không dán vì ngoài phạm vi round 3 (case E2 không được chạy lại).
- Trạng thái DB sau round 3: không có row nào bị sửa/xóa bởi round 3 (A8 chỉ chat; B1 không bấm nút tạo/sửa/xóa nào; mọi query DB là SELECT). Job chờ duyệt `15cc87dc-d339-45a0-b0f5-5c6e3ea4b243` (từ round 2) vẫn còn trên batch `Funny Cats` — đúng thiết kế test, không dọn dẹp.
- Không chạy lại các case khác; kết quả các case đó lấy theo round 2 (A1–A7 PASS ở round 1/2, B1 FAIL→ round 3 PASS như trên, ...). Round 3 chỉ phủ A8 và B1.
