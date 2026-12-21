# 02 — Architecture, Design Patterns, Contracts

## 1. Tổng quan

```
FE (mọi trang seller + admin)
  AssistantRoot (commons/assistant) ── Sheet chat + chips
     │ POST /api/assistant/chat  (axios fetch adapter, responseType "stream")
     │   body: { conversationId?, message, context }
     ▼
BE API: AssistantController
     ├─ StartChatAsync → Result  (lỗi → ProblemDetails như mọi endpoint khác)
     └─ ServerSentEventsResult(StreamAsync(...))  → text/event-stream
              ▼
Application: AssistantService (Facade)
     ├─ AssistantAgentLoop (vòng lặp agent, max 5 vòng tool)
     │     ├─ IAssistantChatModel  ◄── Infrastructure: GeminiAssistantChatModel (Adapter: Google.GenAI + M.E.AI)
     │     ├─ AssistantPromptBuilder (Builder)
     │     └─ AssistantToolRegistry (Registry) → IAssistantTool[] (Strategy)
     │            ├─ Query tools          → IRagService, IWorkflowService, IWorkflowRunService, IBatchService, ...
     │            ├─ ClientAction tools   → trả patch/navigation cho FE tự áp dụng
     │            ├─ Confirmation tools   → tạo AssistantPendingAction (Command), chạy khi user confirm
     │            └─ Interaction tool     → offer_choices (chips)
     └─ IRepository<AssistantConversation|AssistantMessage>, IAssistantPendingActionRepository, IUnitOfWork
```

Toàn bộ agent nằm trong .NET BE. Không LangGraph/LangChain/Python.

## 2. Design patterns (và file mẫu có sẵn để bắt chước)

| Pattern | Áp dụng | Bắt chước file |
|---|---|---|
| **Facade** | `IAssistantService` là cửa duy nhất cho controller | `Application/Features/SupportTickets/ISupportTicketService.cs` |
| **Adapter** | `IAssistantChatModel` (Application) ← `GeminiAssistantChatModel` (Infrastructure). Application không biết SDK | `Application/Abstractions/AI/IGeminiTextGenerationProvider.cs` + `Infrastructure/Services/GeminiTextGenerationProvider.cs` |
| **Strategy** | Mỗi tool 1 class implement `IAssistantTool` | `Application/Abstractions/AI/IAiVideoGenerationStrategy` + factory |
| **Template Method** | `AssistantTool<TArgs>` (parse args → `ExecuteCoreAsync`), `ConfirmableAssistantTool<TArgs>` (validate → preflight → tạo pending action) | — (mới) |
| **Registry** | `AssistantToolRegistry` lọc tool theo role + context | `Application/Features/Workflows/WorkflowCapabilityRegistry.cs` |
| **Builder** | `AssistantPromptBuilder` ghép system prompt + history + context | `Application/Features/ListingContent/ListingPromptBuilder.cs` |
| **Command** | `AssistantPendingAction` lưu tool + args; confirm → BE chạy lại command, re-check quyền sở hữu, idempotent | idempotency của `WorkflowRunService.StartAsync` |
| **Repository + Unit of Work** | `IRepository<T>`, `IAssistantPendingActionRepository` (claim atomic), `IUnitOfWork` | `docs/ARCHITECTURE.md` § Service and repository decisions; claim atomic giống `RagService.ProcessIngestAsync` (`ExecuteUpdateAsync`) |
| **Result object** | Mọi lỗi dự kiến trả `Result.Failure(Error...)`, mã lỗi `assistant.*` | `SupportTicketErrors.cs` |
| **Observer** (FE) | Sau confirm/apply → `setQueryData`/`invalidateQueries`, editor tự cập nhật | `hooks/mutations/use-workflow-run-action.ts` |
| **Reducer** (FE) | `reduceAssistantStreamEvent(state, event)` thuần, store chỉ gọi | — (mới), store state-only theo `rules/` |
| **Strategy map** (FE) | `ASSISTANT_TOOL_LABELS`, handler cho từng `client_action.kind` | — |

## 3. Luật layering (từ `CAPSTONE_BE/docs/ARCHITECTURE.md`)

- `Application` KHÔNG reference `Google.GenAI`/`Microsoft.Extensions.AI`. Chỉ `Infrastructure` reference.
- Controller không chứa logic nghiệp vụ, không inject Infrastructure.
- Service không inject `AppDbContext`. Dùng `IRepository<T>` / focused repository + `IUnitOfWork`.
- Response không trả EF entity. Map sang DTO.
- Tool KHÔNG nhận `userId` từ model. Quyền sở hữu luôn đi qua `ICurrentUser` trong service gốc (`WorkflowService`, `WorkflowRunService`... đã filter `UserId`).
- Tool chạy **tuần tự** (DbContext không thread-safe). Không `Task.WhenAll` tool.

## 4. Data model (PostgreSQL, database-first)

File: `CAPSTONE_BE/scripts/sql/assistant-chatbot.sql`

```sql
BEGIN;

CREATE TABLE IF NOT EXISTS public.assistant_conversations (
    id uuid PRIMARY KEY DEFAULT uuid_generate_v4(),
    user_id uuid NOT NULL REFERENCES public.users(id) ON DELETE CASCADE,
    title varchar(200) NOT NULL,
    created_at timestamp with time zone NOT NULL DEFAULT CURRENT_TIMESTAMP,
    updated_at timestamp with time zone NOT NULL DEFAULT CURRENT_TIMESTAMP,
    deleted_at timestamp with time zone NULL,
    CONSTRAINT chk_assistant_conversations_title CHECK (char_length(btrim(title)) BETWEEN 1 AND 200)
);

CREATE INDEX IF NOT EXISTS idx_assistant_conversations_user_updated
    ON public.assistant_conversations (user_id, updated_at DESC)
    WHERE deleted_at IS NULL;

CREATE TABLE IF NOT EXISTS public.assistant_messages (
    id uuid PRIMARY KEY DEFAULT uuid_generate_v4(),
    conversation_id uuid NOT NULL REFERENCES public.assistant_conversations(id) ON DELETE CASCADE,
    role varchar(20) NOT NULL,
    content text NOT NULL DEFAULT '',
    metadata jsonb NOT NULL DEFAULT '{}'::jsonb,
    model varchar(100) NULL,
    input_tokens integer NULL,
    output_tokens integer NULL,
    created_at timestamp with time zone NOT NULL DEFAULT CURRENT_TIMESTAMP,
    CONSTRAINT chk_assistant_messages_role CHECK (role IN ('user', 'assistant')),
    CONSTRAINT chk_assistant_messages_metadata CHECK (jsonb_typeof(metadata) = 'object'),
    CONSTRAINT chk_assistant_messages_tokens CHECK ((input_tokens IS NULL OR input_tokens >= 0) AND (output_tokens IS NULL OR output_tokens >= 0))
);

CREATE INDEX IF NOT EXISTS idx_assistant_messages_conversation_created
    ON public.assistant_messages (conversation_id, created_at);

CREATE TABLE IF NOT EXISTS public.assistant_pending_actions (
    id uuid PRIMARY KEY DEFAULT uuid_generate_v4(),
    conversation_id uuid NOT NULL REFERENCES public.assistant_conversations(id) ON DELETE CASCADE,
    user_id uuid NOT NULL REFERENCES public.users(id) ON DELETE CASCADE,
    tool_name varchar(100) NOT NULL,
    arguments jsonb NOT NULL,
    title varchar(200) NOT NULL,
    summary text NOT NULL,
    status varchar(20) NOT NULL DEFAULT 'pending',
    result jsonb NULL,
    error_message text NULL,
    expires_at timestamp with time zone NOT NULL,
    created_at timestamp with time zone NOT NULL DEFAULT CURRENT_TIMESTAMP,
    resolved_at timestamp with time zone NULL,
    CONSTRAINT chk_assistant_pending_actions_status CHECK (status IN ('pending', 'executing', 'executed', 'rejected', 'expired', 'failed')),
    CONSTRAINT chk_assistant_pending_actions_arguments CHECK (jsonb_typeof(arguments) = 'object')
);

CREATE INDEX IF NOT EXISTS idx_assistant_pending_actions_user_status
    ON public.assistant_pending_actions (user_id, status);

CREATE INDEX IF NOT EXISTS idx_assistant_pending_actions_conversation
    ON public.assistant_pending_actions (conversation_id);

COMMIT;
```

Lưu ý EF/Npgsql: cột `timestamp with time zone` scaffold ra `DateTime`. Giá trị ghi vào **phải** `DateTimeKind.Utc` → luôn dùng `timeProvider.GetUtcNow().UtcDateTime`. Không dùng `DateTime.Now`.

### `assistant_messages.metadata` (JSON object, camelCase)

```json
{
  "citations": [{ "documentId": "guid", "title": "string", "sourceUrl": "string|null" }],
  "toolCalls": [{ "name": "get_workflow_run", "ok": true }],
  "clientActions": [{ "id": "guid", "kind": "edit_workflow_canvas|navigate", "payload": {} }],
  "pendingActionIds": ["guid"],
  "choices": { "question": "string|null", "options": [{ "label": "string", "value": "string" }], "allowFreeText": true },
  "error": { "code": "string", "message": "string" },
  "kind": "chat|action_result",
  "route": "/workflows"
}
```

Mọi key optional. Message user chỉ có `route`. Message được tạo sau confirm/reject có `kind = "action_result"`.

## 5. HTTP API

Base: `/api/assistant`, `[Authorize(Roles = $"{AuthConstants.UserRole},{AuthConstants.AdminRole}")]` (giống `RagController`).

| Method | Path | Body | Response |
|---|---|---|---|
| POST | `/chat` | `SendAssistantMessageRequestDto` | `text/event-stream` (lỗi trước khi stream → ProblemDetails 400/404/429) |
| GET | `/conversations` | — | `AssistantConversationSummaryResponseDto[]` (20 mới nhất) |
| GET | `/conversations/{id:guid}` | — | `AssistantConversationDetailResponseDto` |
| POST | `/actions/{id:guid}/confirm` | — | `AssistantActionResultResponseDto` |
| POST | `/actions/{id:guid}/reject` | — | `AssistantActionResultResponseDto` |

`/chat` có `[EnableRateLimiting("assistant-chat")]`: fixed window 20 request/phút/user (partition theo `NameIdentifier` claim, fallback IP). Vượt giới hạn → 429.

### DTO (C# records, JSON camelCase qua default `JsonSerializerDefaults.Web` của ASP.NET)

```csharp
public sealed record SendAssistantMessageRequestDto(Guid? ConversationId, string Message, AssistantClientContextDto? Context);

public sealed record AssistantClientContextDto(
    string Route,
    Guid? WorkflowId,
    Guid? RunId,
    IReadOnlyList<string>? SelectedNodeIds,
    AssistantCanvasDto? Canvas);

public sealed record AssistantCanvasDto(
    Guid WorkflowId,
    long Revision,
    bool IsDirty,
    IReadOnlyList<AssistantCanvasNodeDto> Nodes,
    IReadOnlyList<AssistantCanvasEdgeDto> Edges);

public sealed record AssistantCanvasNodeDto(string Id, string Type, string Label, JsonElement Config);
public sealed record AssistantCanvasEdgeDto(string Id, string Source, string Target);

public sealed record AssistantConversationSummaryResponseDto(Guid Id, string Title, DateTime UpdatedAt);

public sealed record AssistantMessageResponseDto(Guid Id, string Role, string Content, JsonElement Metadata, DateTime CreatedAt);

public sealed record AssistantPendingActionResponseDto(
    Guid Id, string ToolName, string Title, string Summary, string Status,
    DateTime ExpiresAt, JsonElement? Result, string? ErrorMessage);

public sealed record AssistantConversationDetailResponseDto(
    Guid Id, string Title,
    IReadOnlyList<AssistantMessageResponseDto> Messages,
    IReadOnlyList<AssistantPendingActionResponseDto> PendingActions);

public sealed record AssistantActionResultResponseDto(
    AssistantPendingActionResponseDto Action,
    AssistantMessageResponseDto Message);
```

Giới hạn validate (`SendAssistantMessageValidator`, FluentValidation):

- `Message`: không rỗng sau trim, ≤ 4000 ký tự.
- `Context.Route`: không rỗng, ≤ 300, bắt đầu bằng `/`.
- `Context.SelectedNodeIds`: ≤ 50 phần tử, mỗi id ≤ 100.
- `Context.Canvas.Nodes`: ≤ 40; `Edges`: ≤ 80; mỗi `Config` serialize ≤ 8 KB; `Type`, `Label` ≤ 100.

Hằng số đặt ở `Application/Features/Assistant/Common/AssistantLimits.cs`:

```csharp
public static class AssistantLimits
{
    public const int MaxMessageLength = 4000;
    public const int MaxToolIterations = 5;
    public const int HistoryWindow = 20;
    public const int PendingActionTtlMinutes = 15;
    public const int MaxCanvasOperations = 20;
    public const int MaxCanvasNodes = 40;
    public const int MaxCanvasEdges = 80;
    public const int MaxNodeConfigBytes = 8192;
    public const int MaxToolResultChars = 12000;
    public const int ConversationListSize = 20;
    public const int TitleLength = 60;
}
```

## 6. SSE protocol

Mỗi event: `event: <type>\ndata: <json một dòng>\n\n`. JSON camelCase. Thứ tự luôn: `conversation` đầu tiên, `done` hoặc `error` cuối cùng (chỉ một trong hai).

| type | data | Khi nào |
|---|---|---|
| `conversation` | `{ conversationId, userMessageId }` | Ngay khi stream bắt đầu |
| `delta` | `{ text }` | Mỗi mảnh text của model |
| `tool_started` | `{ callId, name }` | Trước khi chạy tool |
| `tool_finished` | `{ callId, name, ok }` | Sau khi chạy tool |
| `citations` | `{ items: [{ documentId, title, sourceUrl }] }` | Sau `search_faq` có kết quả |
| `client_action` | `{ id, kind, payload }` | `edit_workflow_canvas` hoặc `navigate` |
| `pending_action` | `{ id, toolName, title, summary, status: "pending", expiresAt }` | Tool cần xác nhận |
| `choices` | `{ question, options: [{ label, value }], allowFreeText }` | `offer_choices` |
| `done` | `{ assistantMessageId, model, inputTokens, outputTokens }` | Kết thúc bình thường |
| `error` | `{ code, message }` | Model lỗi/không cấu hình; vẫn lưu message assistant với `metadata.error` |

`client_action.payload`:

- `edit_workflow_canvas`: `{ workflowId, operations: CanvasOperation[], warnings: string[] }`
- `navigate`: `{ path, label }`

`CanvasOperation` (field nào không liên quan thì null/vắng):

```json
{ "op": "add_node", "ref": "n1", "type": "generate-listing", "label": "Listing", "after": "<nodeId|ref>" }
{ "op": "remove_node", "nodeId": "<id>" }
{ "op": "connect", "source": "<id|ref>", "target": "<id|ref>" }
{ "op": "disconnect", "source": "<id>", "target": "<id>" }
{ "op": "update_config", "nodeId": "<id|ref>", "config": { "...": "..." } }
{ "op": "rename_node", "nodeId": "<id|ref>", "label": "New label" }
```

Model gửi `configJson` (string) vì schema Gemini không chấp nhận object rỗng không có properties; BE parse thành object `config` trước khi gửi xuống FE.

## 7. Agent loop (AssistantAgentLoop.RunAsync)

```
messages = promptBuilder.Build(session)
tools = registry.Resolve(toolContext)
assistantText = ""
endTurn = false
for iteration in 1..MaxToolIterations:
    completed = null
    await foreach update in chatModel.StreamAsync(new(messages, declarations(tools), AllowTools: !endTurn)):
        Text      → assistantText += t; yield delta
        Failed    → yield error; save; yield break
        Completed → completed = update
    if endTurn or completed.ToolCalls empty: break
    messages.Add(completed.Message)
    foreach call in completed.ToolCalls:
        yield tool_started
        outcome = await ExecuteToolSafelyAsync(call)
        foreach evt in outcome.Events: yield evt
        messages.Add(ToolResult(call, outcome.ModelResultJson))
        yield tool_finished
        endTurn |= outcome.EndsTurn
    if iteration == MaxToolIterations: endTurn = true
save assistant message (text, metadata, usage)
yield done
```

- Khi `endTurn` (sau client/confirm/interaction tool, hoặc hết vòng) → chạy **một lượt cuối với `AllowTools: false`** để model viết 1–2 câu ("Bạn bấm Confirm để chạy nhé").
- C# **không cho `yield return` trong `try` có `catch`**. Vì vậy:
  - Adapter Gemini tự bắt exception và trả `AssistantModelUpdate.Failed(...)`.
  - Tool chạy qua `ExecuteToolSafelyAsync` (method thường, không phải iterator) có try/catch, trả outcome lỗi `{"error":"tool_failed"}`.
  - Lưu message dùng `try { ... } finally { await SaveAsync(..., CancellationToken.None) }` (yield trong try/finally là hợp lệ).
- Client ngắt kết nối → `OperationCanceledException` lan ra, `finally` vẫn lưu phần text đã có (nếu không rỗng).

## 8. Tool catalogue

`Kind`: `Query` (tự chạy), `ClientAction` (FE áp dụng), `Confirmation` (cần user confirm), `Interaction` (chips).
`Roles`: `S` = Seller, `A` = Admin.

| Name | Kind | Roles | Args (JSON schema) | Dùng service | EndsTurn |
|---|---|---|---|---|---|
| `search_faq` | Query | S, A | `{ query: string, topK?: integer 1..8 }` | `IRagService.SearchAsync(new(query, topK ?? 5, ContentType: "faq"))` | no |
| `list_workflows` | Query | S | `{}` | `IWorkflowService.ListAsync` | no |
| `get_workflow` | Query | S | `{ workflowId: string }` | `IWorkflowService.GetAsync` | no |
| `get_workflow_run` | Query | S | `{ runId?: string, workflowId?: string }` (đúng 1 cái) | `IWorkflowRunService.GetAsync` / `GetLatestAsync` | no |
| `get_workflow_capabilities` | Query | S | `{}` | `WorkflowCapabilityRegistry.Get()` | no |
| `list_batches` | Query | S | `{}` | `IBatchService.ListAsync` | no |
| `list_batch_products` | Query | S | `{ batchId: string }` | `IBatchService.ListProductsAsync` | no |
| `get_usage_overview` | Query | S | `{ days?: integer enum [7,30,90] }` | `IUsageStatisticsService.GetOverviewAsync` | no |
| `get_subscription_overview` | Query | S | `{}` | `ISubscriptionService.GetOverviewAsync` | no |
| `edit_workflow_canvas` | ClientAction | S (chỉ khi `context.canvas != null`) | `{ operations: [{ op, ref?, type?, label?, after?, nodeId?, source?, target?, configJson? }] }` | `WorkflowCanvasPatchSimulator` + `WorkflowGraphValidator` | **yes** |
| `navigate` | ClientAction | S, A | `{ path: string, label: string }` | whitelist route | no |
| `start_workflow_run` | Confirmation | S | `{ workflowId: string }` | preflight `IWorkflowService.GetAsync` + `WorkflowGraphValidator`; execute `IWorkflowRunService.StartAsync` | **yes** |
| `workflow_run_action` | Confirmation | S | `{ runId: string, action: enum, videoId?: string }` | preflight `IWorkflowRunService.GetAsync` (+ `IVideoArtifactService.ListAsync` cho approve/reject); execute `IWorkflowRunService.ActionAsync` | **yes** |
| `offer_choices` | Interaction | S, A | `{ question?: string, options: [{ label, value }] 2..5, allowFreeText?: boolean }` | — | **yes** |

`workflow_run_action.action` ∈ `cancel`, `resume_mockups`, `retry`, `retry_listing`, `approve_video`, `reject_video`.
**Không** có `regenerate_ai_shot`. Nếu node `generate-video` của workflow có `mode == "ai_shot"` thì `resume_mockups` và `retry` bị từ chối với `{"error":"paid_action_requires_ui"}`, vì `WorkflowRunService.ActionAsync` gọi `quotes.VerifyAsync` cho 2 action này và cần quote token trả phí mà chỉ UI mới có.

Kết quả tool trả cho model (`ModelResultJson`) luôn là JSON object, cắt ≤ `MaxToolResultChars`. Lỗi luôn có dạng `{"error":"<code>","message":"<human readable>"}`, ví dụ `not_found`, `invalid_arguments`, `unsaved_changes`, `paid_action_requires_ui`, `faq_unavailable`, `tool_failed`.

## 9. Bảo mật & an toàn

- LLM không bao giờ thực thi lệnh ghi. Lệnh ghi chỉ chạy ở `ConfirmActionAsync`, do user bấm, sau khi kiểm tra: owner (`user_id`), `status == pending`, chưa hết hạn, claim atomic (`pending → executing`).
- Idempotency: `start_workflow_run` dùng `IdempotencyKey = $"assistant:{pendingActionId}"`. `workflow_run_action` dùng `ExpectedRevision` lưu lúc preflight → run đã đổi thì trả Conflict, user hỏi lại.
- Prompt injection: system prompt ghi rõ nội dung tool/FAQ là **dữ liệu**, không phải chỉ thị. Context từ FE đặt trong khối `<app_context>` và chỉ dùng tham khảo; mọi id phải được tool xác minh qua service (đã filter owner).
- Không log nội dung message hay API key. Log lỗi model chỉ log `error code` + exception type.
- Rate limit 20/phút/user cho `/chat`.

## 10. FE overview

```
src/
├── api/assistant.ts                      # assistantKeys + HTTP + stream
├── types/assistant.ts
├── schemas/assistant.ts                  # zod cho SSE event + composer
├── constants/assistant.ts                # starter chips, tool labels, limits, navigation whitelist
├── helpers/
│   ├── assistant-stream.ts               # SSE parser (thuần)
│   ├── assistant-reducer.ts              # reduceAssistantStreamEvent (thuần)
│   ├── assistant-context.ts              # build context từ route + workflow store (thuần)
│   ├── assistant-canvas-patch.ts         # applyCanvasPatch (thuần)
│   └── assistant-messages.ts             # map DTO → UI message
├── stores/assistant.ts                   # state-only
├── stores/workflow.ts                    # + applyGraphPatch
├── hooks/
│   ├── mutations/use-send-assistant-message.ts
│   ├── mutations/use-confirm-assistant-action.ts
│   ├── mutations/use-reject-assistant-action.ts
│   ├── queries/use-assistant-conversations.ts
│   ├── queries/use-assistant-conversation.ts
│   └── use-assistant-context.ts
└── components/commons/assistant/
    ├── assistant-root.tsx
    ├── assistant-launcher.tsx
    ├── assistant-panel.tsx
    ├── assistant-header.tsx
    ├── assistant-history-menu.tsx
    ├── assistant-message-list.tsx
    ├── assistant-message.tsx
    ├── assistant-message-skeleton.tsx
    ├── assistant-composer.tsx
    ├── assistant-chip.tsx
    ├── assistant-starter-chips.tsx
    ├── assistant-choice-chips.tsx
    ├── assistant-citations.tsx
    ├── assistant-tool-status.tsx
    ├── assistant-pending-action-card.tsx
    ├── assistant-canvas-patch-card.tsx
    └── assistant-navigate-chip.tsx
```

### Chips (yêu cầu UX của user)

| Loại chip | Khi nào hiện | Click |
|---|---|---|
| **Starter chips** | Hội thoại trống | Gửi câu hỏi mẫu theo route (`ASSISTANT_STARTER_CHIPS`) |
| **Choice chips** | Message assistant cuối có `choices` (agent đang hỏi lại hoặc đưa lựa chọn) | Gửi `option.value` như message user; sau đó tất cả chip của message đó disabled |
| **Confirm chips** | `pending_action` status `pending` | `Confirm` → confirm mutation; `Cancel` → reject mutation |
| **Apply chips** | `client_action.kind = edit_workflow_canvas` | `Apply to canvas` → `applyCanvasPatch` + `applyGraphPatch`; `Dismiss` → ẩn |
| **Navigate chip** | `client_action.kind = navigate` | `router.push(path)` (path phải nằm trong whitelist FE) |
| **Retry chip** | Message có `error` | Gửi lại message user gần nhất |

Chip = `Button` shadcn `variant="outline" size="sm"` + `rounded-full`, bọc trong `assistant-chip.tsx`. Confirm chip dùng `variant="default"`, Cancel dùng `variant="ghost"`.
