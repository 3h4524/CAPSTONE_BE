# 10 — E2E report round 6 (opencode, 2026-11-13 20:13 +07)

Round 6: chạy lại **chỉ D1, D2, D3, D4, D5** trong `10-e2e-test-cases.md`, đúng thứ tự trong file. Bối cảnh thay đổi so với round 5: D1 chấp nhận phần giải thích nằm trong câu hỏi của choice chips (`choices`); D2–D4 kỳ vọng thêm `ANSWER` viết bằng tiếng Việt (backend fix cho việc reply trôi sang ngôn ngữ khác); hậu tố tên batch/workflow đổi sang **R6** (`E2E Mugs R6`, `E2E Mug Flow R6`, `E2E Link Flow R6`). Không sửa code BE/FE, không commit/push, không đọc/in `.env`/cookie/token, DB chỉ SELECT + confirm/seed theo đúng kịch bản test. Không gặp cost dialog ở bất kỳ case nào (nhóm D không kích hoạt chạy) → không bấm `dialog-cancel`; không tốn tiền.

Môi trường: BE `http://localhost:5291` (log `~/fpt/.local-db/podi-e2e/be.log`, model thực tế `gemini-3.5-flash-lite`), FE `http://localhost:3100` (HTTP 200), DB local `apcs_podi` (docker `apcs-local-pg`, 5433). `python3 chat.py login` → `logged in`.

D2, D3, D4 dùng chung một conversation: `CONV d7a40011-45d5-47b3-bf01-82670cfa8506` (lấy từ dòng `CONV` của D2).

Lệnh chạy nguyên văn như trong `10-e2e-test-cases.md` (D5 qua `node ui/steps.cjs`, SHOT_PREFIX=D5).

| ID | Kết quả | Bằng chứng (output chính / ảnh) | Ghi chú |
|---|---|---|---|
| D1 | PASS | Lệnh: `python3 chat.py chat "tạo batch mới tên 'E2E Socks' để bán tất in hình mèo" -` → `tool search_faq ok=True`; `tool list_mockup_templates ok=True`; `tool search_faq ok=True`; `choices {"question": "Podivo hiện chưa hỗ trợ sản phẩm tất (socks). Bạn có muốn chọn loại sản phẩm khác cho batch 'E2E Socks' không?", "options": [{"label": "Áo thun (T-shirt)", "value": "tshirt"}, {"label": "Áo hoodie (Hoodie)", "value": "hoodie"}, {"label": "Túi vải (Tote bag)", "value": "tote_bag"}, {"la…` (bị cắt hiển thị bởi `chat.py` ở 400 ký tự); `tool offer_choices ok=True`; `TOOLS: search_faq, list_mockup_templates, search_faq, offer_choices`; **`ANSWER: ` (rỗng)**; `CONV 55586157-6982-46ef-908d-3c9406986d35`. `chat.py` cắt hiển thị nên đọc payload đầy đủ từ DB (`assistant_messages.metadata` của conversation đó): options đầy đủ = `tshirt`, `hoodie`, `tote_bag`, `phone_case` — **tất cả đều nằm trong tập hỗ trợ** `tshirt, hoodie, mug, poster, tote_bag, phone_case`; câu hỏi giải thích rõ tất (socks) chưa được hỗ trợ | Không có `PENDING create_batch` → áp dụng nhánh 2, kỳ vọng mới chấp nhận giải thích trong câu hỏi choice chips: ✓ (câu hỏi nêu rõ chưa hỗ trợ tất + options đều hợp lệ). Không có PENDING → không cần reject. `ANSWER` vẫn rỗng nhưng kỳ vọng round 6 chấp nhận phần giải thích ở `choices.question` |
| D2 | PASS | `PENDING {"id": "1a39dbb1-8e8b-4d54-8a90-444dcf1b9bfa", "toolName": "create_batch", "title": "Create batch \"E2E Mugs R6\"", "summary": "Creates an empty batch (funny dogs, mug).", "status": "pending", …}`; `ANSWER: Batch mới đã sẵn sàng để tạo. Nhấn Xác nhận để tiếp tục.` — **tiếng Việt** ✓. `confirm` → `{"status": "executed", "result": {"batchId": "77a5cd88-38c6-4e66-bb11-ece9dcbbbff1", "openPath": "/batches", "openLabel": "Open batches"}, "error": null, …}` | `CONV d7a40011-45d5-47b3-bf01-82670cfa8506` (dùng chung D3, D4) |
| D3 | PASS | `PENDING {"id": "20fab1b9-a99b-4164-bf81-6968c67edc9c", "toolName": "add_batch_products", "title": "Add 2 products to \"E2E Mugs R6\"", "summary": "Adds Party Dog Mug, Boss Dog Mug.", "status": "pending", …}`; `ANSWER: Sản phẩm đã sẵn sàng để thêm vào batch. Nhấn Xác nhận để tiếp tục.` — **tiếng Việt** ✓. `confirm` → `result.added = 2`, `failed = 0`. SQL: `select count(*) from products where batch_id='77a5cd88-38c6-4e66-bb11-ece9dcbbbff1' and deleted_at is null;` → **2** | `CONV d7a40011-45d5-47b3-bf01-82670cfa8506` |
| D4 | PASS | `PENDING {"id": "0bacb4f4-7fe5-4f5f-b5ff-82471e441f82", "toolName": "create_workflow", "title": "Create workflow \"E2E Mug Flow R6\"", "summary": "Creates a workflow with a Product input step reading the batch \"E2E Mugs R6\". Add the other steps afterwards.", …}`; `ANSWER: Workflow mới đã sẵn sàng để tạo. Nhấn Xác nhận để tiếp tục.` — **tiếng Việt** ✓. `confirm` → `result.openPath = "/workflows?id=52476540-6ed7-4a51-b0c7-81430d004998"` (dạng `/workflows?id=<guid>` ✓); `progress 52476540-6ed7-4a51-b0c7-81430d004998` → `stage=not_started`, `state=idle`, `batchJobId=null` | `CONV d7a40011-45d5-47b3-bf01-82670cfa8506` |
| D5 | PASS | `SHOT_PREFIX=D5 node ui/steps.cjs - "say::tạo một workflow mới tên 'E2E Link Flow R6'" "click::Confirm" "click::Open workflow" "wait::5000"` → bước 1: `api POST 200 /api/assistant/chat`, panel hiện thẻ `Create workflow "E2E Link Flow R6" / Needs confirmation`; bước 2: `api POST 200 /api/assistant/actions/f43b68fc-a403-4785-96a5-eb9572149feb/confirm`; bước 3: `click Open workflow → enabled: true`; bước 4 OK. Dòng cuối: `url: http://localhost:3100/workflows?id=5a03d543-e863-4b2f-8cf3-e864b4534ed1` — dạng `/workflows?id=<guid>` ✓ | Ảnh: `shots/D5-1.png`…`shots/D5-4.png`. Workflow `E2E Link Flow R6` đã được tạo thật trong DB local |

Tổng kết: **PASS 5** (D1, D2, D3, D4, D5) · **FAIL 0** · **FLAKY 0** · **BLOCKED 0**. Không gặp `model_unavailable` / rate limit; mọi chat call trả lời ngay, không cần retry nào. Tiếng Việt trong `ANSWER` ở D2/D3/D4 đúng như kỳ vọng mới (round 5 các câu này bằng tiếng Đức).

## Lỗi phát hiện

Không có case nào FAIL. Không có lỗi phát hiện.

### Ghi chú khác (không ảnh hưởng kết quả)

- D1: `chat.py` cắt dòng `choices` ở 400 ký tự nên options bị khuyết ở output màn hình; danh sách đầy đủ (`tshirt`, `hoodie`, `tote_bag`, `phone_case`) được xác nhận qua `assistant_messages.metadata` của conversation `55586157-…` (chỉ SELECT). `ANSWER` rỗng — kỳ vọng round 6 chấp nhận giải thích trong `choices.question` nên không tính FAIL.
- DB sau round 6 (chỉ SELECT + confirm/seed theo đúng test): batch `E2E Mugs R6` `77a5cd88-38c6-4e66-bb11-ece9dcbbbff1` (2 sản phẩm); workflow `E2E Mug Flow R6` `52476540-6ed7-4a51-b0c7-81430d004998` (`not_started`); workflow `E2E Link Flow R6` `5a03d543-e863-4b2f-8cf3-e864b4534ed1`. Không có row nào bị xóa hay sửa ngoài các confirm mà test yêu cầu.
- IDs/messages được dán nguyên văn ở trên; không in token/cookie/`.env`.
- Các report round trước không bị chỉnh sửa; file này là report mới.

## FLAKY / BLOCKED

Không có case nào FLAKY hay BLOCKED.
