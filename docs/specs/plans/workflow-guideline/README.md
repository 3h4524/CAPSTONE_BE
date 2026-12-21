# Report: Hệ thống Workflow — trạng thái hiện tại (bản theo `merge-version-mc4`)

> Bản v2 của report trước. Hiệu chỉnh theo worktree `~/fpt/CAPSTONE_FE-guide` tạo từ **nhánh tích hợp 4 (`origin/merge-version-mc4` @ `5e2f83f`)**, để không lẫn với code đang làm ở `~/fpt/CAPSTONE_FE` (`feat/admin-i18n`).
> Ngày: 2026-11-17 · FE review base: `5e2f83f` (detached HEAD, worktree `CAPSTONE_FE-guide`) · BE review base: `merge-version-sc4` @ `f10644b` (không đổi)

## 0–1. TL;DR & Verify

- **Worktree mới**: `~/fpt/CAPSTONE_FE-guide` @ `5e2f83f` = `origin/merge-version-mc4` (fetch ngày 2026-11-17, gồm 2 commit `a8289f9` + `5e2f83f` "fix(mobile): show one close button on the node settings sheet and the whole photo in the mock-up editors" so với `6037abe`). Detached HEAD; `node_modules` là **symlink** trỏ `~/fpt/CAPSTONE_FE/node_modules` (xóa worktree không xóa node_modules thật). `CAPSTONE_FE-guide` **không** lẫn với thay đổi chưa commit của `feat/admin-i18n` (admin-i18n files).
- **Local `merge-version-mc4` (6037abe) đang outdated so với origin** — report này theo origin tip. Nếu định nghĩa "nhánh tích hợp 4" là local ref thì 2 commit phone-editor sẽ không nằm trong base.
- Delta so với bản report v1 (base `6037abe`): **6 file**, trong đó workflow: `panel-header.tsx` (+`PanelHeaderCloseContext`), `editor-panel-sheets.tsx` (Sheet cấp `false`), test mới `panel-header.test.tsx`. Phone photo editors (`print-area-editor.tsx`, `mockup-image-edit-dialog.tsx`, `mockup-view-photo-editor.tsx`) cũng đổi nhưng ngoài phạm vi workflow.
- **Tests re-run trong worktree**: 679 pass (selection chính: `src/components/workflows` + helpers/stores/schemas/hooks liên quan) + 2 pass `panel-header.test.tsx` + 8 pass `assistant-workflow-command-card.test.tsx` → **689/689 xanh**. BE không đổi: Application filter Workflows **2935 pass**, Api filter Workflow **275 pass**.
- Chưa chạy: FE lint/build toàn repo, BE full solution, **browser/E2E** (không có dev stack; `.env` BE trỏ Neon shared — không tự khởi động).

## 2. Bức tranh tổng thể: 2 engine, 1 canvas

(Không đổi so với bản v1 — cùng commit graph; chi tiết đầy đủ ở §5–§6 bên dưới.)

- **Engine 1 — Batch job (client-driven, `api/batch-jobs`)**: `prompt-synthesis → design-image → design-approval → apply-mockup` chạy từ canvas như batch job qua `useBatchRun`; server giữ job state (`queued/running/paused` → `completed/partially_completed/failed`) + `deriveNodeStatuses` map sang canvas node statuses.
- **Engine 2 — Server run**: sau khi mockup xong, FE import composites (`importGeneratedMockups`, 3 concurrent) rồi:
  - **Batch video run**: `POST /api/workflows/{id}/run-groups` (1 video/design, tối đa 10, `waiting_for_targets`), hoặc
  - **Single run**: `POST /api/workflows/{id}/runs` → `WorkflowRunService.StartAsync`.
- Server: `approval-gate` → `generate-video` (worker lease 2 phút, ≤2 render/seller) → `review-video` → `export-zip` → (`publish-printify`/`publish-etsy` nền qua `WorkflowPublishService`).
- **Run estimate chỉ hiện một lần trên nút Run** (`GET /api/workflows/{id}/run-estimate` → FE `confirmRunCost`); không bước trả phí nào hỏi lại.
- Resume: run `cancelled` có thể `resume` (settings mới chỉ làm lại clip bị ảnh hưởng); failed/stopped **không tính allowance** (`UsageAllowanceService`).
- Statuses **BE**: run `running|waiting_for_input|waiting_for_review|completed|failed|cancelled`; group `waiting_for_targets|running|…`; checkpoint `pending|running|waiting_for_input|waiting_for_review|succeeded|failed|cancelled|skipped`.
- Statuses **FE canvas** (`toCanvasStatus`, `helpers/workflow-run.ts:349-360`): `running|success(!)|failed|waiting_for_input|waiting_for_review|cancelled|skipped|idle` — từ vựng khác BE, phải dịch qua lại (`success` ≠ `succeeded`).

## 3. Route & layout — `/workflows` (seller-only, không đổi cấu trúc)

Route: `src/app/(private)/workflows/page.tsx` → `WorkflowEditorPage` (ReactFlowProvider) → `WorkflowWorkspace`. Group `(private)` bắt buộc `requireSeller` (admin → `/unauthorized`). Metadata `robots noindex`.

**Anatomy (desktop)**:
1. **`WorkflowToolbar`** (`toolbar/workflow-toolbar.tsx`):
   - trái: `WorkflowBackButton` (guard unsaved) · `EditorPanelSheets` (**< xl**: 2 Sheets — palette trái, node settings phải) · `WorkflowSwitcher` (chọn/tạo workflow),
   - phải: Undo · Redo · **Validate** (ShieldCheck) · **Run**/**Stop** (Square) · **Save** · `WorkflowActionsMenu` (Rename/Duplicate/Delete).
   - ⚠️ **Thay đổi ở mc4**: node settings Sheet (phone) giờ dùng **close button của Sheet**; `PanelHeader` trong panel ẩn close riêng qua `PanelHeaderCloseContext={false}` (`editor-panel-sheets.tsx` cấp context; `panel-header.tsx` render `null` khi `showClose=false` và chừa `pr-8`). Sheet close cũng đóng được trạng thái không-select-node (`ValidationIssues`) — trước đây hiện 2 nút X.
2. **`AllowanceBanner`** — cảnh báo hết quota plan, ngay dưới toolbar.
3. **3 cột**: trái `NodePalette` (`hidden lg:block`, `w-64`, 4 category, 12 node types, drag-drop/click, khóa khi run) · giữa `WorkflowCanvas` (React Flow: `fitView`, `MiniMap` ≥ md, `Controls`, `Background dots`, Shift+drag box select, `ShortcutCheatsheet` top-right — **ẩn trên coarse pointer**, `SelectionToolbar` contextual) · phải `ResizableAside` **`NodeConfigPanel`** (kéo 288–760px, số ở `localStorage("apcs.workflows.panel-width")`; chế độ `results`/`settings` khi có run; mặc định hiện `ValidationIssues`).
4. **`RunGroupBar`** — render `null` (`run/run-group-bar.tsx:33`). Thanh tiến trình group đã gỡ; tiến trình xem ở node panels + canvas statuses + SignalR.
5. **Assistant**: `(private)/layout.tsx` mount `AssistantRoot` toàn app; khi mở, màn workflows bị đẩy `xl:pr-(--assistant-inset)`. Assistant điều khiển Continue qua `use-panel-continue-command.ts` (mockup-panel, run-group-panel lắng nghe; TTL `ASSISTANT_PANEL_CONTINUE_TTL_MS`).

**Phone/tablet (< lg)**: palette & config thành Sheets; default view = **`WorkflowStepList`** (`steps/workflow-step-list.tsx`) thay canvas — tab "flow" (card từng step; tap → inline expand, hoặc full-screen Sheet cho `generate-video|review-video|generate-listing`) + tab "checks" (badge số lỗi); toggle "View diagram" bật canvas.

**URL params drive state** (`useSearchParams`): `id` (workflow mở) · `batch` (deep-link từ Batches, apply 1 lần rồi bị xóa khỏi URL) · `job` (batch job đang theo dõi) · `then=video` (video chờ mockup xong) · `run` (video run) · `group` (run group).

**State (zustand)**: `stores/workflow.ts` (nodes/edges, history ≤50, `isDirty`, `isRunning`, `focusRequest` fly-to-node, undo/redo, clipboard Ctrl+C/V riêng) · `stores/workflow-run.ts` (`job`, `batchJobId`, `mockupState`) · `stores/workflow-command.ts` (assistant: `save|run|continue`) · `stores/workflow-connection.ts` (drag-connection hover). Server state = TanStack Query; workflow fetch `hooks/queries/use-workflows|use-workflow|use-run-group…`.

## 4. Catalog 12 node + luật kết nối + validate

**Node types** (`constants/workflow.ts`), theo category:

| Trigger | AI generation | Review | Output |
|---|---|---|---|
| product-input | prompt-synthesis, design-image, apply-mockup, generate-video, generate-listing | design-approval, approval-gate, review-video | export-zip, publish-printify, publish-etsy |

**RUN_ORDER**: `product-input → prompt-synthesis → design-image → design-approval → apply-mockup → approval-gate → publish-printify (nhánh) → generate-video → review-video → export-zip → publish-etsy`. `generate-listing` **không** nằm trong line; `publish-printify` **không** nằm trong line (chỉ rẽ từ `apply-mockup|approval-gate`, không downstream).

**Default workflow tự tạo** ("Etsy POD pipeline"): 9 nodes (không listing/publish), layout cố định (`DEFAULT_WORKFLOW_POSITIONS`), normalize qua `applyCompactDefaultLayoutIfStillVertical`.

**Luật kết nối** (FE `helpers/workflow-graph.ts`, BE `WorkflowGraphValidator.cs` — cùng rule, 2 ngôn ngữ, **nguy cơ drift**):
- Line steps nối đúng step kế trong RUN_ORDER (`lineIssues`), hoặc qua một `generate-listing` xen giữa;
- `publish-printify`: đúng 1 nguồn duy nhất, chỉ từ `apply-mockup|approval-gate`; không gì nối ra từ nó;
- Video pipeline cần đúng 1 lần mỗi step: `product-input, apply-mockup, approval-gate, generate-video, review-video`; `export-zip` optional ≤1; design steps ≤1 lần, chỉ trước apply-mockup; `approval-gate` yêu cầu upstream approval cho `generate-video`;
- Publish-no-video pipeline: `product-input → apply-mockup → approval-gate` rồi publish steps; cấm review-video/export-zip.
- Validation hiển thị: nút **Validate** + `ValidationIssues` (khi không select node) + badge "checks" trên phone + FE chặn `onConnect` (`isConnectionAllowed`).
- **Server vẫn validate khi Run** (`WorkflowGraphValidator.Validate` trong `WorkflowRunService.StartAsync`) — client không lách được.

## 5. Cách dùng end-to-end (user journey — không đổi)

**Entry 1 — từ Batches (chính):** `/batches` → chọn batch → nút **"Run in workflow"** → `/workflows?batch=<id>` → Product input tự trỏ vào batch.

**Entry 2 — sidebar:** WORKSPACE → Workflows. Lần đầu → auto-tạo "Etsy POD pipeline".

**Flow chuẩn:**
1. Mở `/workflows` → canvas thấy 9 node default (hoặc workflow đã lưu).
2. **Product input**: chọn Batch + Product. → 3. **Prompt synthesis**: Design template + Art style + Extra instructions. → 4. **Design image**: provider (Ideogram 4.0 ~$0.03 / Gemini ~$0.067), aspect ratio. → 5. **Design approval** (manual|auto). → 6. **Apply mock-up**: chọn templates + colors/backgrounds per template + `mockupTarget` (zip|printify). → 7. **Mockup Approval** (manual|auto). → 8. **Generate Video**: Standard Showcase (miễn phí) hoặc AI Scene Video (6 templates, 1–4 scenes, 4/6/8s/scene, ≤30s, MiniMax H3/H3-Lite 768P, Portrait/Landscape). → 9. **Review Video** (manual|auto; QA/Etsy fail → chờ manual). → 10. **Export ZIP**. → 11. (Tuỳ chọn) **Push to Printify** / **Publish to Etsy** (draft listing). → 12. **Run** → **cost estimate** → xác nhận → phase 1 (design job) → tự nối tiếp phase 2 (video/publish) sau khi mockup xong (`then=video`). → 13. **Continue** → mockups được import (Cloudinary) → run group `waiting_for_targets` → approve mockups từng design → **Continue** → 1 child run/design (≤10) → planner → render → `waiting_for_review`. → 14. **Review** → Approve → Export → ZIP. → 15. **Save** (Save / Ctrl+S / assistant) — optimistic locking bằng `expectedRevision`; switching khi dirty → popup discard; `beforeunload`. → 16. **Phone**: step-list thay canvas; tap → expand/full-screen Sheet; tab "checks"; nút "View diagram".

**Continue** (assistant hoặc nút trong panel) đi qua `workflow-command` store + `usePanelContinueCommand` — choke point tốt nhất cho wizard tự động advance.

## 6. i18n (không đổi)

`react-i18next`, namespace `common` only, **en default** (`i18n/client.ts`), vi qua localStorage/UserPreferencesSync; **parity en↔vi tuyệt đối** (`workflowEditor` 439 keys, `workflowConfig` 779 keys mỗi ngôn ngữ — đếm leaf). Strings mới phải thêm cả 2 file.

## 7. Prior art & pattern reusable (không đổi)

- **`/batches` "How it works"**: section collapsible numbered steps (`batch-workspace.tsx`) + entry từ `BatchSummaryCard` dropdown (`CircleHelp`). Mẫu gần nhất với "guide".
- **`dashboard/onboarding-checklist.tsx`** + `ONBOARDING_STEPS`: checklist điều hướng (không phải stepper spotlight).
- **`ShortcutCheatsheet`**: Dialog liệt kê 11 shortcuts, trigger `Keyboard` top-right canvas (desktop only).
- **shadcn Dialog/Sheet/Popover/Tooltip** đầy đủ trong `components/ui/*`; **KHÔNG có** react-joyride/driver.js/intro.js/shepherd trong deps.
- Rules: guideline cho workflow đặt trong `components/workflows/` (≥2 màn thì `commons/`).

## 8. Điểm cần lưu ý / rủi ro cho "khung hướng dẫn từng bước"

1. **Hai layout rời nhau** (desktop canvas vs phone step-list) — tour desktop vô nghĩa trên phone; cần 2 nhánh nội dung hoặc giới hạn viewport/pointer.
2. **Assistant panel** đẩy canvas `--assistant-inset` — overlay/spotlight phải tính inset hoặc đóng assistant trước khi chạy guide.
3. **Run = tiền** (~cents–$): guide chỉ **chỉ dẫn**, tuyệt đối không tự bấm Run/Continue thay user.
4. **State gắn URL**: nhiều panel điều khiển qua `searchParams` (`job|run|group|then=video`); guide tự set URL có thể làm lệch run thật.
5. **Auto-create "Etsy POD pipeline"**: seller mới thấy canvas đầy 9 node — guide phải đoán first-run state nếu muốn menu "bắt đầu từ đâu".
6. **`isDirty` + beforeunload + discard guard**: điều hướng trong guide → trigger modal khó chịu; wizard cần tự xử lý hoặc tránh chuyển trang.
7. **Phone config Sheet (mc4)**: chỉ còn **1 close button** (của Sheet); `PanelHeader` ẩn nút close riêng qua `PanelHeaderCloseContext={false}` — anchor/overlay bám vào nút X phải phân biệt 2 context (desktop panel = close trong `PanelHeader`; phone Sheet = close của Sheet).
8. **Node panel kéo giãn 288–760px**, Sheets mở/đóng theo viewport, `ShortcutCheatsheet`/`SelectionToolbar` là overlay top-right/contextual — z-index guide phải trên hết (canvas overlay `z-10`).
9. **`RunGroupBar` render null** — **không** neo anchor vào "bar above canvas" (đã gỡ). Anchor hợp lệ: toolbar buttons, palette items, canvas nodes (`.react-flow__node[data-id]`), `PanelHeader`, step cards (phone), `ShortcutCheatsheet` trigger, `AllowanceBanner`.
10. **Validation drift FE↔BE**: guide đừng khẳng định "danh sách lỗi đầy đủ" từ client; nói "Run sẽ báo nếu còn lỗi" — server vẫn validate lại.
11. **i18n en+vi parity**: mọi copy của guide phải song ngữ (en default).
12. **Codebase base đang nhặt nhặt (rebase)**: mc4 vừa chuyển phone layout sub-panel; nhánh guideline rebase vào mc4 sẽ chạm `editor-panel-sheets.tsx`/`panel-header.tsx` nếu guide nằm cùng vùng — tách file riêng để tránh conflict.
13. **Một điểm chưa có**: không có chỗ nào trong UI workflow hiện tại là "guide"; thêm entry point (nút `?`/menu) là quyết định thiết kế mới, không có pattern sẵn ngoài `CircleHelp` ở Batches.

## 9. Số liệu verify (bản theo worktree)

- Worktree `CAPSTONE_FE-guide` @ `5e2f83f`: **689 tests xanh** (679 selection chính: `components/workflows` + `helpers/workflow-{graph,config,run-batch-videos,run-prepare,steps}` + `stores/{workflow,workflow-design-scope}` + `schemas/workflow` + `hooks/use-workflow*` + `hooks/use-run-group-sync` + `use-workflow-commands`; + 2 `panel-header.test.tsx`; + 8 `assistant-workflow-command-card`).
- BE (không đổi): Application filter Workflows **2935 pass**, Api filter Workflow **275 pass** (debug build trên `merge-version-sc4`).
- ~34.2k dòng FE `*workflow*` (delta mc4: +65 dòng); ~10.2k dòng BE `Application/Features/Workflows` + controllers/hub/workers.
- Docs: `CAPSTONE_BE/docs/VIDEO_WORKFLOWS.md` (phạm vi MVP ban đầu — pipeline 6 bước; code đã mở rộng design + publish).
- `tests/browser/*.spec.ts` tồn tại (vd `combined-workflow.spec.ts`) — **chưa chạy**, là nguồn E2E verify thật nếu cần.

## 10. Options cho phần guideline (để bạn/reviewer quyết định)

- **A. Collapsible "How it works"** như `/batches` (numbered steps, toggle từ toolbar/menu) — rẻ nhất, pattern sẵn có, không overlay.
- **B. Dialog/Sheet stepper** (shadcn) — "next/next" UX, ít risk layout, nhất quán rules; nội dung tĩnh + anchor text.
- **C. Spotlight tour library** (driver.js/react-joyride) — spotlight thật, nhưng **chưa có dependency**, phải xử lý assistant inset + phone step-list + song ngữ.
- **D. Hybrid**: A mặc định mọi user + C chỉ cho seller mới (first-run detection: default workflow chưa từng save / localStorage flag).

**Câu hỏi cho reviewer**: (1) mọi claim §3/§5/§8 có khớp base `5e2f83f` không; (2) bỏ sót trạng thái FE↔BE nào ở §2/§4; (3) anchor hợp lệ §8.9 có đủ cho tour; (4) parity/testing i18n đã ổn cho copy song ngữ.

---

**Hướng làm việc tiếp**: worktree detached @ `5e2f83f`; khi chốt phương án A–D, tôi sẽ tạo nhánh (vd `feat/workflow-guideline`) từ `origin/merge-version-mc4` trong worktree này trước khi code (quy ước `feat/*` ≤50 chars). `node_modules` symlink chỉ để chạy test nhanh — xóa worktree không ảnh hưởng repo chính.
