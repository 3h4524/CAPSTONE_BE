# 09 — Podi chạy trọn workflow qua chat

Branch: `feat/podi-chat-run` ở cả hai repo (tách từ `merge-version-sc4` / `merge-version-mc4`).

## Quyết định đã chốt (2026-11-12)

1. **Podi ra lệnh, FE thực thi.** Nút Run trên màn workflow do FE điều phối (`useWorkflowExecution.start`): dialog chi phí → batch job design → duyệt design → generate mockup → import → run group / run đơn → duyệt mockup → AI quote → duyệt video → export/publish. Không có API BE nào làm trọn chuỗi này, nên Podi chỉ đưa ra nút; FE chạy đúng code của nút Run/Save.
2. **Hỗ trợ cả workflow có sẵn lẫn bắt đầu từ con số 0** (tạo workflow, batch, sản phẩm qua chat) — đợt C.
3. **Bước tốn tiền giữ ở dialog có sẵn** (`askCostConfirm`). Podi chỉ báo giá qua tool chỉ đọc `estimate_run_cost`, không có thẻ xác nhận giá trong chat.
4. **Podi tự báo khi run chờ user** — làm luôn, không gọi Gemini cho tới khi user bấm.
5. **Không dùng Gemini Interactions API** (`previous_interaction_id`): SDK .NET 1.27 chưa hỗ trợ, tools/system vẫn phải gửi lại mỗi lượt, interaction gắn với 1 API key trong khi Podi xoay key khi 429, và vòng lặp tự viết lại lịch sử. Thay vào đó: log token cached, giữ phần đầu prompt ổn định.

## Bản đồ trạng thái (tóm tắt)

| Bước | Tín hiệu | Ai tiếp tục |
|---|---|---|
| Design đang tạo | `BatchJob.Status` queued/running/paused | worker |
| Chờ duyệt design | job completed/partially_completed + product `image_review_required` | user: `PUT batch-jobs/{id}/design-images/approval` rồi FE generate mockup |
| Design xong | job completed, không còn chờ duyệt | FE (generate mockup → import → start group) |
| Chờ duyệt mockup (batch) | `WorkflowRunGroup.Status = waiting_for_targets` | user: review mockup → (AI quote) → `POST run-groups/{id}/confirm` |
| Chờ duyệt mockup (run đơn) | run `waiting_for_input` ở approval-gate | user: review → action `resume_mockups` (+quote token nếu AI) |
| Duyệt video | run (hoặc run con của group) `waiting_for_review` | user: action `approve_video`/`reject_video` |
| Lỗi | run `failed` / job `failed` / run con failed | `retry`, `retry-failed`, … |

`POST /api/workflows/{id}/runs` **bỏ qua** phần design/mockup → `start_workflow_run` giờ từ chối workflow có bước design.

## Đợt A — nền (xong, PR BE #97 / FE #109)

BE:
- `run_workflow`, `save_workflow` (ClientAction, cần canvas mở). Lỗi graph của canvas hiện tại chỉ là cảnh báo trên thẻ.
- `estimate_run_cost` (Query, đọc `IRunCostEstimateService`).
- `get_run_progress` (Query) + `GET /api/assistant/workflows/{workflowId}/run-progress` (Seller), dùng chung `AssistantRunProgressReader` → `stage`, `state`, `nextStep`, số lượng, lỗi, danh sách target.
- `start_workflow_run` trả `needs_workflow_screen` cho workflow có bước design.
- System prompt: hướng dẫn run/cost/progress/save; node catalog đứng trước ngày/role; log `Assistant model usage` (input/cached/output).
- Test: `WorkflowCommandToolsTests`, `AssistantRunProgressReaderTests`, controller, prompt builder, start run.

FE:
- Client action `run_workflow` / `save_workflow` → `AssistantWorkflowCommandCard` → store `workflow-command` → `useWorkflowCommands` trong toolbar gọi đúng Save/Run (dirty thì save rồi run; đang bận thì báo).
- Nhắc run: `useAssistantRunProgress` (poll 20s khi run chưa xong hoặc đang được theo dõi) + `getAssistantRunNudge` → chấm trên launcher + thanh "What now?" phía trên ô chat.
- Test: card, hook, helper.

## Đợt B — các bước duyệt qua chat (xong: `review_designs`, `review_mockups`, `continue_run` dùng chung cho sau duyệt design và sau duyệt mockup; video dùng `workflow_run_action` + `targets[].runId`)

Pattern chung: dùng thẻ xác nhận (`ConfirmableAssistantTool`) cho thao tác BE thuần; dùng client action cho bước mà FE phải nối tiếp.

- `review_designs` (Confirmation): duyệt/loại design của job (tất cả hoặc theo sản phẩm). Sau khi duyệt, FE phải generate mockup → client action `continue_run` gọi `applySelectionAndGenerateMockups` / phần video tiếp theo qua command store (thêm kind `continue`).
- `review_mockups` (Confirmation): approve/reject mockup theo design (`POST mockup-assets/{id}/review`, cần `MetadataRevision`).
- `confirm_run_group` (client action): bấm Continue của `RunGroupPanel` — giữ dialog AI quote ở FE (quyết định 3).
- Mở rộng `workflow_run_action` cho run con của group (approve/reject video theo design, retry), chọn run qua `get_run_progress.targets`.
- `get_run_progress` trả thêm id cần cho các tool trên (jobId, groupId, runId từng target) trong tool memory.

## Đợt C — trọn vòng (xong: `create_workflow`, `create_batch`, `add_batch_products`, link `openPath` sau khi chạy)

- `create_workflow` (Confirmation): từ mô tả hoặc mẫu dựng sẵn (`STARTER_WORKFLOW_DEFINITION`), rồi `navigate` tới canvas.
- `create_batch`, `add_batch_products` (Confirmation): tên + mô tả sản phẩm; import CSV vẫn ở UI.
- Export/publish: link tải export của run group, mở bước publish; trạng thái publish trong `get_run_progress`.
- Nhắc run trên mọi trang cho workflow được theo dõi (hiện có, mở rộng lưu `watchedWorkflowId` qua reload nếu cần).

## Kiểm thử thủ công (DB local `apcs_podi`)

1. Mở workflow "Etsy POD pipeline" → "chạy workflow này" → thẻ Run → bấm → dialog chi phí giống nút Run.
2. Sửa canvas chưa lưu → "lưu lại" → thẻ Save → lưu; "thêm bước X rồi chạy" → thẻ edit + thẻ "Save and run".
3. "chạy cái này tốn bao nhiêu?" → Podi đọc tổng và các dòng, nói app sẽ hỏi xác nhận.
4. Đang ở `/dashboard`: "chạy workflow Etsy POD pipeline" → Podi mở workflow (needs_workflow_screen) thay vì chạy sai nhánh.
5. Khi run dừng ở duyệt design/mockup/video → chấm vàng trên launcher, thanh "What now?" → Podi trả lời bước tiếp theo và nút mở workflow.
6. Kiểm tra log `Assistant model usage` có `cached` > 0 ở các lượt sau trong cùng hội thoại.
