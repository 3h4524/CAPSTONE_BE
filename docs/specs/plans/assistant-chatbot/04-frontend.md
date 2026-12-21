# 04 — Frontend (`~/fpt/CAPSTONE_FE`)

Đọc trước khi code: `AGENTS.md`, `rules/README.md`, `rules/01` → `rules/08` (đặc biệt `02-component-structure.md`, `03-forms-and-pending-state.md`, `04-types.md`, `05-data-fetching-and-mutations.md`).

Bắt đầu FE **sau khi BE xong B6** (cần endpoint thật để verify). F1–F3 có thể code trước dựa trên contract ở `02-architecture.md`.

`PNPM=/home/nhat/.nvm/versions/node/v22.20.0/bin/pnpm`

---

## F0 — Setup + commit docs rule

```bash
cd ~/fpt/CAPSTONE_FE
$PNPM install --frozen-lockfile
$PNPM test
$PNPM exec tsc --noEmit
git add rules/05-data-fetching-and-mutations.md rules/README.md
git commit -m "docs: document cookie-based auth and streaming in api client rules"
```

Ghi lại số test pass của baseline để so sánh. Baseline fail → báo user, không tự sửa test cũ.

Cài skeleton (chưa có trong `components/ui`):

```bash
npx shadcn@latest add skeleton
```

Commit: `chore: add shadcn skeleton component`.

---

## F1 — Types, schemas, constants, API, helpers

### `src/types/assistant.ts`

Mirror chính xác contract ở `02-architecture.md` § 5–6. Tối thiểu:

```ts
import type { WorkflowNodeType } from "@/types/workflow";

export type AssistantRole = "user" | "assistant";

export type AssistantCitation = { documentId: string; title: string; sourceUrl: string | null };

export type AssistantChoiceOption = { label: string; value: string };

export type AssistantChoices = { question: string | null; options: AssistantChoiceOption[]; allowFreeText: boolean };

export type AssistantCanvasOperationKind = "add_node" | "remove_node" | "connect" | "disconnect" | "update_config" | "rename_node";

export type AssistantCanvasOperation = {
  op: AssistantCanvasOperationKind;
  ref?: string | null;
  type?: WorkflowNodeType | null;
  label?: string | null;
  after?: string | null;
  nodeId?: string | null;
  source?: string | null;
  target?: string | null;
  config?: Record<string, unknown> | null;
};

export type AssistantCanvasPatchPayload = { workflowId: string; operations: AssistantCanvasOperation[]; warnings: string[] };

export type AssistantNavigatePayload = { path: string; label: string };

export type AssistantClientAction =
  | { id: string; kind: "edit_workflow_canvas"; payload: AssistantCanvasPatchPayload }
  | { id: string; kind: "navigate"; payload: AssistantNavigatePayload };

export type AssistantClientActionState = "idle" | "applied" | "dismissed";

export type AssistantPendingActionStatus = "pending" | "executing" | "executed" | "rejected" | "expired" | "failed";

export type AssistantPendingAction = {
  id: string;
  toolName: string;
  title: string;
  summary: string;
  status: AssistantPendingActionStatus;
  expiresAt: string;
  result?: unknown;
  errorMessage?: string | null;
};

export type AssistantToolActivity = { callId: string; name: string; status: "running" | "ok" | "failed" };

export type AssistantError = { code: string; message: string };

export type AssistantUiMessage = {
  id: string;
  role: AssistantRole;
  content: string;
  citations: AssistantCitation[];
  choices: AssistantChoices | null;
  choicesUsed: boolean;
  clientActions: AssistantClientAction[];
  clientActionStates: Record<string, AssistantClientActionState>;
  pendingActionIds: string[];
  tools: AssistantToolActivity[];
  error: AssistantError | null;
  isStreaming: boolean;
  createdAt: string;
};

export type AssistantCanvasContext = {
  workflowId: string;
  revision: number;
  isDirty: boolean;
  nodes: { id: string; type: WorkflowNodeType; label: string; config: Record<string, unknown> }[];
  edges: { id: string; source: string; target: string }[];
};

export type AssistantClientContext = {
  route: string;
  workflowId: string | null;
  runId: string | null;
  selectedNodeIds: string[];
  canvas: AssistantCanvasContext | null;
};

export type SendAssistantMessageInput = { conversationId: string | null; message: string; context: AssistantClientContext | null };

export type AssistantConversationSummary = { id: string; title: string; updatedAt: string };

export type AssistantMessageDto = { id: string; role: AssistantRole; content: string; metadata: Record<string, unknown>; createdAt: string };

export type AssistantConversationDetail = {
  id: string;
  title: string;
  messages: AssistantMessageDto[];
  pendingActions: AssistantPendingAction[];
};

export type AssistantActionResult = { action: AssistantPendingAction; message: AssistantMessageDto };
```

`AssistantStreamEvent` = `z.infer` của schema bên dưới (export lại từ types).

### `src/schemas/assistant.ts`

- `assistantStreamEventSchema = z.discriminatedUnion("type", [...])`, đủ 10 event ở 02 § 6. Mỗi event: `z.object({ type: z.literal("delta"), data: z.object({ text: z.string() }) })`...
- `assistantComposerSchema = z.object({ message: z.string().trim().min(1, "Type a message").max(ASSISTANT_MAX_MESSAGE_LENGTH) })` + `type AssistantComposerValues = z.infer<...>`.
- `assistantMessageMetadataSchema` (mọi key optional, `.passthrough()` không cần) dùng khi map DTO lịch sử.

### `src/constants/assistant.ts`

```ts
export const ASSISTANT_MAX_MESSAGE_LENGTH = 4000;
export const ASSISTANT_CANVAS_MAX_NODES = 40;
export const ASSISTANT_NODE_CONFIG_MAX_BYTES = 8192;

export const ASSISTANT_TOOL_LABELS: Record<string, string> = {
  search_faq: "Searching help articles",
  list_workflows: "Loading your workflows",
  get_workflow: "Reading the workflow",
  get_workflow_run: "Checking the run",
  get_workflow_capabilities: "Checking available steps",
  list_batches: "Loading batches",
  list_batch_products: "Loading products",
  get_usage_overview: "Reading usage",
  get_subscription_overview: "Reading your plan",
  edit_workflow_canvas: "Preparing canvas changes",
  navigate: "Preparing a link",
  start_workflow_run: "Preparing the run",
  workflow_run_action: "Preparing the run action",
  offer_choices: "Preparing options",
};

export const ASSISTANT_STARTER_CHIPS: { match: (pathname: string) => boolean; chips: string[] }[] = [
  { match: (p) => p.startsWith("/admin"), chips: ["How do I add an FAQ article?", "How does RAG ingestion work?", "What can you help me with?"] },
  { match: (p) => p === "/workflows", chips: ["Why did my last run fail?", "Explain the selected step", "Add a listing content step", "Run this workflow"] },
  { match: (p) => p.startsWith("/batches"), chips: ["List my batches", "How do I import products from Excel?"] },
  { match: (p) => p.startsWith("/usage") || p.startsWith("/subscription"), chips: ["Summarise my usage this month", "What does my plan include?"] },
  { match: () => true, chips: ["What can you help me with?", "How do I create my first workflow?", "Show my workflows"] },
];

export const ASSISTANT_NAVIGATION_PATTERNS: RegExp[] = [
  /^\/(dashboard|workflows|batches|styles|design-templates|api-keys|usage|market-opportunities|support|subscription|profile)$/,
  /^\/workflows\?id=[0-9a-fA-F-]{36}(&run=[0-9a-fA-F-]{36})?$/,
  /^\/admin\/(dashboard|revenue|analytics|support-tickets|subscription-plans|rag-ingest|users|test-reports)$/,
];
```

UI text là tiếng Anh, khớp với UI hiện tại. Bot tự trả lời theo ngôn ngữ user.

### `src/api/assistant.ts`

Bắt chước `src/api/video-workflow.ts` + `src/api/workflows.ts` (key factory).

```ts
import axios from "axios";

import { api } from "@/api/client";
import { createAssistantStreamParser, readStreamErrorBody } from "@/helpers/assistant-stream";
import type { AssistantActionResult, AssistantConversationDetail, AssistantConversationSummary, AssistantStreamEvent, SendAssistantMessageInput } from "@/types/assistant";

export const assistantKeys = {
  all: ["assistant"] as const,
  conversations: () => [...assistantKeys.all, "conversations"] as const,
  conversation: (id: string | null) => [...assistantKeys.conversations(), id] as const,
};

export const listAssistantConversations = async (signal?: AbortSignal) =>
  (await api.get<AssistantConversationSummary[]>("/api/assistant/conversations", { signal })).data;

export const getAssistantConversation = async (id: string, signal?: AbortSignal) =>
  (await api.get<AssistantConversationDetail>(`/api/assistant/conversations/${id}`, { signal })).data;

export const confirmAssistantAction = async (id: string) =>
  (await api.post<AssistantActionResult>(`/api/assistant/actions/${id}/confirm`)).data;

export const rejectAssistantAction = async (id: string) =>
  (await api.post<AssistantActionResult>(`/api/assistant/actions/${id}/reject`)).data;

export const streamAssistantChat = async (
  input: SendAssistantMessageInput,
  onEvent: (event: AssistantStreamEvent) => void,
  signal: AbortSignal
): Promise<void> => {
  const response = await api
    .post<ReadableStream<Uint8Array>>("/api/assistant/chat", input, {
      adapter: "fetch",
      responseType: "stream",
      signal,
      headers: { Accept: "text/event-stream" },
    })
    .catch(async (error: unknown) => {
      if (axios.isAxiosError(error)) await readStreamErrorBody(error);
      throw error;
    });
  const reader = response.data.getReader();
  const decoder = new TextDecoder();
  const parser = createAssistantStreamParser();
  for (;;) {
    const { done, value } = await reader.read();
    if (done) break;
    parser.push(decoder.decode(value, { stream: true })).forEach(onEvent);
  }
  parser.push(decoder.decode()).forEach(onEvent);
  parser.flush().forEach(onEvent);
};
```

`for (;;)` có thể bị eslint chặn. Nếu bị, đổi sang `while (true)` với điều kiện thoát ở `done`. Không thêm `eslint-disable`.

### `src/helpers/assistant-stream.ts`

- `createAssistantStreamParser()` → `{ push(chunk: string): AssistantStreamEvent[]; flush(): AssistantStreamEvent[] }`:
  - Buffer chuỗi, chuẩn hoá `\r\n` → `\n`, tách theo `\n\n`.
  - Mỗi block: dòng `event: X` → type; các dòng `data: ...` nối bằng `\n`; bỏ dòng bắt đầu `:`.
  - `JSON.parse(data)` → `assistantStreamEventSchema.safeParse({ type, data })`. Lỗi → `log.warn` (từ `helpers/log.ts`) rồi bỏ qua.
- `readStreamErrorBody(error: AxiosError)`: nếu `error.response?.data` là `ReadableStream` thì đọc thành text, `JSON.parse` (thất bại thì giữ text), gán lại `error.response.data` để `getErrorMessage` đọc được ProblemDetails. Status 429 mà body rỗng → gán `{ title: "You're sending messages too quickly. Try again in a minute." }`. Mở `helpers/error-message.ts` để biết field nào được đọc.

### `src/helpers/assistant-reducer.ts` (thuần)

```ts
export type AssistantChatState = {
  conversationId: string | null;
  messages: AssistantUiMessage[];
  pendingActions: Record<string, AssistantPendingAction>;
  streamingMessageId: string | null;
};

export const createUserMessage = (content: string): AssistantUiMessage => ...;
export const createAssistantPlaceholder = (): AssistantUiMessage => ...;
export const reduceAssistantStreamEvent = (state: AssistantChatState, event: AssistantStreamEvent): AssistantChatState => ...;
```

| event | Thay đổi |
|---|---|
| `conversation` | `conversationId`; đổi id message user tạm (message user cuối) thành `userMessageId` |
| `delta` | nối `text` vào `content` của message đang stream |
| `tool_started` | push `{ callId, name, status: "running" }` |
| `tool_finished` | cập nhật status `ok`/`failed` |
| `citations` | gộp, distinct theo `documentId` |
| `client_action` | push vào `clientActions`, state `idle` |
| `pending_action` | thêm vào `pendingActions` map + `pendingActionIds` |
| `choices` | set `choices`, `choicesUsed = false` |
| `done` | đổi id message đang stream thành `assistantMessageId`, `isStreaming = false`, `streamingMessageId = null` |
| `error` | set `error`, `isStreaming = false`, `streamingMessageId = null` |

Event đến khi `streamingMessageId == null` thì bỏ qua (trừ `conversation`).

### `src/helpers/assistant-messages.ts`

- `toAssistantUiMessage(dto: AssistantMessageDto): AssistantUiMessage`: đọc `metadata` qua `assistantMessageMetadataSchema.safeParse`. `choicesUsed` = true cho mọi message không phải assistant cuối.
- `toAssistantChatState(detail: AssistantConversationDetail): AssistantChatState`.

### `src/helpers/assistant-context.ts` (thuần)

```ts
export const buildAssistantContext = (input: {
  pathname: string;
  search: string;
  workflow: Pick<WorkflowEditorState, "workflowId" | "revision" | "isDirty" | "nodes" | "edges" | "selectedNodeIds" | "videoRunId">;
}): AssistantClientContext => ...;
```

- `route = pathname + search` (cắt ≤ 300).
- Trên `/workflows` có `?id=` trùng `workflow.workflowId` → điền `workflowId`, `runId` (`?run=` hoặc `videoRunId`), `selectedNodeIds`, `canvas` (≤ 40 node; config nào serialize > 8192 bytes thì thay bằng `{}`). Ngoài ra `canvas = null`, `selectedNodeIds = []`.
- Đọc `WorkflowEditorState` type từ `stores/workflow.ts` (export type nếu chưa export).

### `src/helpers/assistant-canvas-patch.ts` (thuần)

```ts
export type CanvasPatchSkip = { operation: AssistantCanvasOperation; reason: string };
export type CanvasPatchResult = { nodes: WorkflowNode[]; edges: WorkflowEdge[]; applied: number; skipped: CanvasPatchSkip[] };

export const applyCanvasPatch = (nodes: WorkflowNode[], edges: WorkflowEdge[], operations: AssistantCanvasOperation[]): CanvasPatchResult => ...;
export const describeCanvasOperation = (operation: AssistantCanvasOperation, nodes: WorkflowNode[]): string => ...;
```

- Dùng lại `createWorkflowNode`, `isConnectionAllowed` (`helpers/workflow-graph.ts`), `addEdge` (`@xyflow/react`, giống `stores/workflow.ts` `connect`), `NODE_CARD_WIDTHS`, `WORKFLOW_NODE_DEFINITIONS` (`constants/workflow.ts`).
- `refMap: Map<string, string>`; `resolve(x)` = `refMap.get(x)` hoặc id node tồn tại.
- `add_node` vị trí: có `after` → `{ x: after.x + NODE_CARD_WIDTHS[after.type] + 80, y: after.y }`; không có → `{ x: maxX + 360, y: nodes[0]?.position.y ?? 0 }`. `label` có thì ghi đè `data.label`.
- `connect`: tạo `Connection { source, target, sourceHandle: null, targetHandle: null }`, kiểm `isConnectionAllowed(connection, edges, nodes)`, ok → `addEdge`.
- Mọi op lỗi → push `skipped` với reason tiếng Anh ngắn. Không throw.
- Không mutate input (trả mảng mới).
- `describeCanvasOperation` ví dụ: `Add "Listing Content" after "Product Input"`, `Connect "Apply Mockup" → "Mockup Approval"`, `Update settings of "Generate Video"`.

Commit: `feat: add assistant types, api client and stream helpers`.

---

## F2 — Stores

### `src/stores/assistant.ts` (state-only, bắt chước `stores/sidebar.ts` / `stores/workflow.ts`)

```ts
type AssistantState = AssistantChatState & {
  isOpen: boolean;
  selectedConversationId: string | null;
  setOpen: (open: boolean) => void;
  toggleOpen: () => void;
  startNewConversation: () => void;
  selectConversation: (id: string) => void;
  loadConversation: (state: AssistantChatState) => void;
  beginExchange: (userMessage: AssistantUiMessage, placeholder: AssistantUiMessage) => void;
  applyStreamEvent: (event: AssistantStreamEvent) => void;
  stopStreaming: () => void;
  failStreaming: (error: AssistantError) => void;
  upsertPendingAction: (action: AssistantPendingAction) => void;
  appendMessage: (message: AssistantUiMessage) => void;
  markChoicesUsed: (messageId: string) => void;
  setClientActionState: (messageId: string, actionId: string, state: AssistantClientActionState) => void;
};
```

`applyStreamEvent` gọi `reduceAssistantStreamEvent`. Không gọi API trong store.

### `src/stores/workflow.ts`

Thêm action (cạnh `addNode`):

```ts
applyGraphPatch: (nodes: WorkflowNode[], edges: WorkflowEdge[]) => void;
```

```ts
applyGraphPatch: (nodes, edges) =>
  set((state) => ({ nodes, edges, isDirty: true, ...pushHistory(state, "assistant", false) })),
```

Một lần áp patch = một entry undo.

Commit: `feat: add assistant store and workflow graph patch action`.

---

## F3 — Hooks

Theo `rules/05` § 8: 1 file 1 hook, gọi wrapper gốc, không import `useQuery`/`useMutation` từ `@tanstack/react-query`.

| File | Nội dung |
|---|---|
| `hooks/queries/use-assistant-conversations.ts` | `useQuery({ queryKey: assistantKeys.conversations(), queryFn: () => listAssistantConversations(), enabled, staleTime: 30_000 })` — tham số `enabled: boolean` (chỉ khi menu lịch sử mở). Wrapper `hooks/queries/use-query.ts` nhận `queryFn: () => Promise<T>` (không có `signal`). |
| `hooks/queries/use-assistant-conversation.ts` | `useQuery({ queryKey: assistantKeys.conversation(id), queryFn: () => getAssistantConversation(id!), enabled: Boolean(id), onSuccess: (detail) => useAssistantStore.getState().loadConversation(toAssistantChatState(detail)) })` |
| `hooks/mutations/use-send-assistant-message.ts` | `useMutation({ mutationFn: ({ input, signal }) => streamAssistantChat(input, (event) => useAssistantStore.getState().applyStreamEvent(event), signal), suppressErrorToast: true, onSuccess: () => void client.invalidateQueries({ queryKey: assistantKeys.conversations() }) })` |
| `hooks/mutations/use-confirm-assistant-action.ts` | `mutationFn: confirmAssistantAction`; `onSuccess(result)`: `upsertPendingAction(result.action)`, `appendMessage(toAssistantUiMessage(result.message))`, invalidate `["workflow-runs"]`, `workflowKeys.all`, `assistantKeys.conversation(conversationId)` |
| `hooks/mutations/use-reject-assistant-action.ts` | giống confirm, không cần invalidate workflow |
| `hooks/use-assistant-chat.ts` | Hook điều phối, cho component dùng: `{ send(text: string): void; stop(): void; retryLast(): void; isStreaming: boolean }` |

`use-assistant-chat.ts`:

- `usePathname()`. **Không** dùng `useSearchParams` (tránh phải bọc Suspense ở layout); lấy `window.location.search` lúc gửi.
- `send(text)`:
  1. Trim, rỗng hoặc đang stream thì bỏ qua.
  2. `beginExchange(createUserMessage(text), createAssistantPlaceholder())`.
  3. `context = buildAssistantContext({ pathname, search: window.location.search, workflow: useWorkflowStore.getState() })`.
  4. `controllerRef.current = new AbortController()`.
  5. `sendMessage({ input: { conversationId, message: text, context }, signal }, { onError: (error) => axios.isCancel(error) || signal.aborted ? stopStreaming() : failStreaming({ code: "request_failed", message: getErrorMessage(error) }) })`.
- `stop()` → `controllerRef.current?.abort()`.
- `retryLast()` → gửi lại content của message user cuối.

Commit: `feat: add assistant query, mutation and chat hooks`.

---

## F4 — Components + mount

Folder `src/components/commons/assistant/`. 1 file 1 component. Dùng shadcn: `Sheet`, `ScrollArea`, `Button`, `Card`, `Badge`, `Textarea`, `Form`, `DropdownMenu`, `Tooltip`, `Spinner`, `Skeleton`. Icon `lucide-react`. Không comment trong code.

| Component | Trách nhiệm |
|---|---|
| `assistant-root.tsx` | `"use client"`. Chỉ render khi `useAuthStore` có `user`. Render `AssistantLauncher` + `AssistantPanel`. |
| `assistant-launcher.tsx` | `Button size="icon"` tròn, icon `Sparkles`, `fixed right-4 z-40`; `bottom-4` mặc định, `bottom-44` khi `pathname === "/workflows"` (để tránh `MiniMap` của React Flow). Tooltip "Ask the assistant". `aria-label="Open assistant"`. Click → `toggleOpen`. |
| `assistant-panel.tsx` | `Sheet open={isOpen} onOpenChange={setOpen}`, `SheetContent side="right" className="flex w-full flex-col gap-0 p-0 sm:max-w-md"`. Gồm Header, MessageList, Composer. |
| `assistant-header.tsx` | `SheetTitle` "Assistant", nút "New chat" (`startNewConversation`), `AssistantHistoryMenu`. |
| `assistant-history-menu.tsx` | `DropdownMenu`; mở thì gọi `useAssistantConversations(enabled)`; loading → 3 `Skeleton` dòng; click item → `selectConversation(id)`. |
| `assistant-message-list.tsx` | `ScrollArea`, auto scroll xuống cuối khi `messages` đổi (`useEffect` + ref, chỉ scroll, không fetch). Rỗng → `AssistantStarterChips`. Đang tải conversation (`useAssistantConversation(selectedConversationId).isPending`) → `AssistantMessageSkeleton`. |
| `assistant-message.tsx` | Bubble user phải (`bg-primary text-primary-foreground`), assistant trái (`bg-muted`), `whitespace-pre-wrap`. Theo thứ tự: tool status → content → citations → client action cards → pending action cards → choice chips → error + Retry chip. Placeholder đang stream, chưa có text, không có tool → `Spinner` nhỏ. |
| `assistant-message-skeleton.tsx` | 3 bubble `Skeleton` xen kẽ trái/phải. |
| `assistant-composer.tsx` | RHF + zod (`assistantComposerSchema`) + shadcn `Form`. `Textarea` 1–5 dòng. Enter gửi, Shift+Enter xuống dòng. Đang stream → nút Stop (`Square` icon) thay nút Send. Đếm ký tự khi > 3500. Submit → `send(values.message)`, `form.reset()`. |
| `assistant-chip.tsx` | `Button variant={variant ?? "outline"} size="sm" className="h-7 rounded-full px-3 text-xs"`, props `{ label, onClick, disabled?, variant?, icon? }`. |
| `assistant-starter-chips.tsx` | Lấy chips từ `ASSISTANT_STARTER_CHIPS` theo `pathname`, click → `send(chip)`. |
| `assistant-choice-chips.tsx` | Hiện `question` (nếu có) + chips; disabled khi `choicesUsed` hoặc đang stream. Click → `markChoicesUsed(messageId)` + `send(option.value)`. |
| `assistant-citations.tsx` | "Sources" + `Badge variant="secondary"` theo title; có `sourceUrl` → link mở tab mới (`rel="noreferrer"`). |
| `assistant-tool-status.tsx` | Mỗi tool: `Spinner` khi running, `Check` khi ok, `TriangleAlert` khi failed + label từ `ASSISTANT_TOOL_LABELS` (fallback: tên tool). |
| `assistant-pending-action-card.tsx` | `Card` gồm title, summary, `Badge` status. `pending` → chip **Confirm** (`variant="default"`) + **Cancel** (`variant="ghost"`), disabled khi mutation `isPending`. `executing` → Spinner. `executed` → "Done". `rejected` → "Cancelled". `expired` → "Expired. Ask again." `failed` → `errorMessage`. Dùng `useConfirmAssistantAction` / `useRejectAssistantAction` (destructure + alias). `onError` tại call-site: 409 → reload conversation (`invalidateQueries(assistantKeys.conversation(id))`). |
| `assistant-canvas-patch-card.tsx` | `Card` "Proposed canvas changes" + list `describeCanvasOperation` + warnings (màu amber). Chip **Apply to canvas** (disabled + tooltip "Open this workflow to apply" khi `useWorkflowStore.workflowId !== payload.workflowId` hoặc pathname khác `/workflows`) và **Dismiss**. Apply → `applyCanvasPatch` → `applyGraphPatch` → `setClientActionState(applied)` → toast: `success` "Changes applied. Remember to save." hoặc `warning` "N change(s) skipped" (+ reasons). Đã applied/dismissed → hiện trạng thái, ẩn chip. |
| `assistant-navigate-chip.tsx` | Path match `ASSISTANT_NAVIGATION_PATTERNS` → chip `ArrowUpRight` + label, click → `router.push(path)` + `setOpen(false)` nếu màn hình < `sm`. Không match → không render. |

Mount:

- `src/app/(private)/layout.tsx`: `<AuthGuard><AppShell>{children}</AppShell><AssistantRoot /></AuthGuard>`.
- `src/app/(admin)/layout.tsx`: `<AuthGuard requireAdmin>{children}<AssistantRoot /></AuthGuard>`.

Component > ~150 dòng → tách tiếp. `.map()` render > ~30 dòng → tách sub-component.

Commit: `feat: add app-wide assistant chat panel with chips`.

---

## F5 — Admin RAG FAQ option

- `src/api/rag.ts`: thêm `"faq"` vào union `contentType` của `RagIngestRequest`.
- `src/components/admin/admin-rag-ingest-shell.tsx`: thêm `["faq", "FAQ"]` vào `CONTENT_TYPES`.
- Kiểm tra chỗ khác filter theo content type (`grep -rn '"policy"' src`) và bổ sung `faq` nếu là danh sách đóng.

Commit: `feat: allow faq content type in admin rag ingest`.

---

## F6 — Component tests

Viết test theo `05-testing.md` § 2. Dùng `src/test/render-query-hook.tsx`, `src/test/factories`, mocks có sẵn. Mock `@/api/assistant` bằng `vi.mock`.

Commit: `test: cover assistant chat components`.

---

## F7 — Manual verify FE + BE

Chạy BE (5291) + FE (3001) theo `01-environment.md`, chạy các kịch bản `05-testing.md` § 3 trên UI. Nếu opencode có Playwright MCP thì chụp screenshot launcher ở `/dashboard` và `/workflows` (kiểm tra không đè MiniMap), panel mở, pending card, canvas patch card. Lưu ảnh vào `~/fpt/plans/assistant-chatbot/screens/`.

Checkpoint: báo user.
