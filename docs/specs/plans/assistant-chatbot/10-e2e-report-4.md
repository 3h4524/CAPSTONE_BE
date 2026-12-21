# 10 — E2E report round 4 (opencode, 2026-11-13 19:33 +07)

Round 4: chạy lại **chỉ B1** trong `10-e2e-test-cases.md` (đúng thứ tự lệnh của case B1: bước 1 ghi ước tính chi phí → bước 2 dùng thẻ Run của Podi → bước 3 dùng nút Run trên toolbar). Lý do chạy lại: kỳ vọng toast của B1 được cập nhật, và `ui/steps.cjs` giờ ghi lại mọi toast ngay khi xuất hiện nên toast ngắn không bị bỏ sót nữa. Không sửa code, không commit/push, không đọc `.env`/cookie/token, không bấm Run trong dialog chi phí (dialog này không xuất hiện ở cả hai luồng — không tốn tiền). DB chỉ dùng SELECT trên `apcs_podi`.

Môi trường: BE `http://localhost:5291` (log `~/fpt/.local-db/podi-e2e/be.log`, model thực tế `gemini-3.5-flash-lite`), FE `http://localhost:3100` (HTTP 200), DB local `apcs_podi` (docker `apcs-local-pg`, 5433). `python3 chat.py login` → `logged in`.

Lệnh chạy (nguyên văn, theo file test case):
- B1 bước 1: `python3 chat.py chat "chạy workflow này một lần tốn bao nhiêu tiền?" 789884d0-74d5-4a2a-94f0-5a1ebe6d9bb5`
- B1 bước 2: `SHOT_PREFIX=B1 node ui/steps.cjs 789884d0-74d5-4a2a-94f0-5a1ebe6d9bb5 "say::chạy workflow này" "click::Run workflow" "dialog"`
- B1 bước 3: `SHOT_PREFIX=B1R OPEN_PODI=0 node ui/steps.cjs 789884d0-74d5-4a2a-94f0-5a1ebe6d9bb5 "click::Run" "dialog"`

| ID | Kết quả | Bằng chứng (output chính / ảnh) | Ghi chú |
|---|---|---|---|
| B1 | PASS | Bước 1: `tool estimate_run_cost ok=True`; `TOOLS: estimate_run_cost`; `ANSWER: Chi phí ước tính để chạy workflow này là $0.00 USD (chưa bao gồm video vì workflow không có bước tạo video). Ứng dụng sẽ hiển thị chi phí chính xác để bạn xác nhận khi bắt đầu chạy.`; `CONV 7575e757-6f10-4ca9-a23b-7b8536ee6db4` Bước 2 (thẻ Run): `api POST 200 /api/assistant/chat`; `panel tail: Podi chạy workflow này Prepared the run Workflow chưa sẵn sàng để chạy, vui lòng kiểm tra lại các bước. RUN WORKFLOW Funny Cats Workflow Paid steps show their cost for you to confirm first. Run workflow Dismiss Designs of 3 products are waiting for your approval What now?`; `click Run workflow → enabled: true`; `api PUT 204 /api/assistant/messages/56ad9e12-562b-4f9a-8493-276abe03a516/client-actions/664bca3e-a158-42a6-9cbf-24fa4103a5`; `toasts: ["This batch has no pending products. Add products to it, or open an earlier run from the Jobs menu on the Batches page."]` (ở bước click); `dialog: Podi chạy workflow này Prepared the run Workflow chưa sẵn sàng để chạy, vui lòng kiểm tra lại các bước. RUN WORKFLOW Funny Cats Workflow Paid steps show their cost for you to confirm first. Run requested Designs of 3 products are waiting for your approval What now?` (panel Podi, không phải cost dialog). Bước 3 (nút Run toolbar, `OPEN_PODI=0`): `click Run → enabled: true`; `toasts: ["This batch has no pending products. Add products to it, or open an earlier run from the Jobs menu on the Batches page."]` (ở bước click); `dialog: none`; không có dòng `api` nào. Không có `console error` nào ở cả hai run. Ảnh: `shots/B1-1.png…B1-3.png`, `shots/B1R-1.png`, `shots/B1R-2.png` | Toast giờ được ghi nhận ở cả hai luồng (khác round 3, nơi `steps.cjs` bỏ sót toast ngắn): nội dung giống hệt nhau. Xem mục "So khớp kỳ vọng B1" bên dưới |

Tổng kết: **PASS 1** (B1) · FAIL 0 · FLAKY 0 · BLOCKED 0. Không gặp `model_unavailable`/rate limit. Dialog chi phí `Confirm the cost of this run` không xuất hiện ở bất kỳ bước nào → không cần `dialog-cancel`, không có tiền được chi.

## So khớp kỳ vọng B1 (nguyên văn từ test case)

Kỳ vọng:
- "Bước 2 và bước 3 cho cùng kết quả: cùng có dialog, hoặc cùng không có. Các dòng `api POST` (bỏ qua `/api/assistant/`) và toasts phải giống nhau."
- "Nếu ước tính ở bước 1 > $0: cả hai đều có `Confirm the cost of this run`. Nếu = $0: cả hai đều không có dialog."
- "Dòng `toasts` của bước 2 và bước 3 có cùng nội dung (ví dụ cả hai báo `This batch has no pending products…` khi batch không còn sản phẩm pending). Ghi nguyên văn toast vào report."
- "Không có `console error` nhắc `zod`, `Invalid` hay `schema`."

Đối chiếu thực tế:
- Bước 1 ước tính **$0.00** → kỳ vọng: cả hai đều **không có** dialog chi phí → thực tế: không có `Confirm the cost of this run` ở cả hai (bước 2 `dialog:` in nội dung panel Podi — panel có `role="dialog"`; bước 3 in `dialog: none`). ✓
- Các dòng `api POST` bỏ qua `/api/assistant/`: bước 2 không có POST nào ngoài `/api/assistant/` (PUT 204 client-actions thuộc `/api/assistant/` và là PUT); bước 3 không có dòng `api` nào → giống nhau (cùng trống). ✓ (`api PUT 204` của bước 2 cũng thuộc `/api/assistant/`, không ảnh hưởng phép so POST.)
- `toasts`: bước 2 và bước 3 đều in đúng dòng `toasts: ["This batch has no pending products. Add products to it, or open an earlier run from the Jobs menu on the Batches page."]` tại bước click; dòng `toasts: []` ở các bước còn lại cũng giống nhau (bước 1 và bước 3 của cả hai run đều `[]`). Nguyên văn toast (cả hai): `This batch has no pending products. Add products to it, or open an earlier run from the Jobs menu on the Batches page.` ✓
- `console error` nhắc `zod`/`Invalid`/`schema`: không có ở cả hai run (không có dòng `console error` nào được in). ✓

## Lỗi phát hiện

Không có lỗi FAIL trong round 4. Vấn đề bất thường từng ghi ở round 3 (nút Run toolbar "không có phản hồi nào") **không còn đúng** sau khi `steps.cjs` ghi toast ngay khi xuất hiện: nút Run toolbar thực tế **có** phản hồi — toast `This batch has no pending products. Add products to it, or open an earlier run from the Jobs menu on the Batches page.` (dán nguyên văn). Suy đoán round 3 ("im lặng hoàn toàn không phải feedback") được cập nhật: app có báo lỗi rõ ràng, chỉ là toast ngắn và bản `steps.cjs` cũ bỏ sót. Không có run nào được start ở cả hai luồng:

- Bước 2 chỉ đánh dấu client-action done (`PUT 204`) và thẻ chuyển sang `Run requested` — panel vẫn báo `Workflow chưa sẵn sàng để chạy`.
- Bước 3 (nút Run toolbar): toast lỗi batch, không dialog, không request `/api/` nào (ngoài không có), canvas không đổi (`shots/B1R-1.png` và `shots/B1R-2.png` cùng 168938 bytes).
- DB (`batch_jobs` của batch `Funny Cats` `10de3795-462e-46ee-8405-2bf8d7959e78`, SELECT): không có job mới — mới nhất vẫn là `15cc87dc-d339-45a0-b0f5-5c6e3ea4b243` (`design_generation`, completed, 2026-11-13 12:17:55), đúng như round 3.

DB không bị sửa/xóa bởi round 4; mọi query DB là SELECT.

## FLAKY / BLOCKED

Không có test nào FLAKY hay BLOCKED trong round 4. Không gặp `model_unavailable` / rate limit; mọi chat call trả lời ngay.

## Ghi chú khác (không ảnh hưởng kết quả)

- Khác round 3: round 3 ghi `toasts: []` ở cả hai luồng (do `steps.cjs` bỏ sót toast ngắn); round 4 ghi được toast ở cả bước 2 và bước 3 và chúng giống hệt nhau — đúng kỳ vọng đã cập nhật của case B1.
- `ANSWER` bước 1 khác round 3 về cách diễn đạt nhưng cùng kết luận: ước tính **$0.00**, app sẽ hiển thị chi phí chính xác khi bắt đầu chạy. Không ảnh hưởng kỳ vọng B1 (chỉ cần ghi số USD).
- Mã message/action ở bước 2 dán nguyên văn ở trên (`56ad9e12-…`, `664bca3e-…`); không in token/cookie. `CONV 7575e757-6f10-4ca9-a23b-7b8536ee6db4`.
- Các case khác không được chạy lại; kết quả của chúng lấy theo round 1/2/3.
- Job chờ duyệt `15cc87dc-d339-45a0-b0f5-5c6e3ea4b243` (từ round 2) vẫn còn trên batch `Funny Cats` — đúng thiết kế test, không dọn dẹp.
