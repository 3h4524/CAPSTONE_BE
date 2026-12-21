# 07 — Round 2 improvements (12 tasks, 0–11)

Đọc file này rồi làm đúng thứ tự task. Luật trong `README.md` (mục "Luật bắt buộc cho opencode") vẫn áp dụng; file này ghi đè mọi chỗ khác nếu mâu thuẫn.

## Bối cảnh bắt buộc

- BE: `~/fpt/CAPSTONE_BE`, nhánh `feat/assistant-chatbot`. FE: `~/fpt/CAPSTONE_FE`, nhánh `feat/workflow-chatbot`. Không tạo nhánh, không worktree, không rebase.
- **Không push.** Chỉ commit local. Mỗi task = 1 commit, một dòng, dạng `feat: ...` / `fix: ...` / `perf: ...`, < 200 ký tự, không body, không `Co-Authored-By`.
- Không comment trong code. Không thêm package. Không đọc/sửa/in `.env` hay `~/fpt/.local-db/*.env`.
- Không chạy app live (không `run-be.sh`, `run-fe.sh`, không gọi Gemini). Chỉ unit test.
- BE test: `export DOTNET_ROOT=$HOME/.dotnet PATH=$HOME/.dotnet:$PATH; cd ~/fpt/CAPSTONE_BE; dotnet test Capstone.sln`.
- FE: dùng pnpm `/home/nhat/.nvm/versions/node/v22.20.0/bin/pnpm`. Test `pnpm test`; lint chỉ file đã sửa `pnpm exec eslint <files> --fix`; `pnpm exec tsc --noEmit`; cuối cùng `pnpm build`.
- Code mẫu để bắt chước: BE `Application/Features/Assistant/*`, test ở `tests/APCS.Application.UnitTests/Features/Assistant/*` và `tests/APCS.Infrastructure.UnitTests/Services/*`. FE `src/components/commons/assistant/*`, `src/helpers/assistant-*.ts` (+ `.test.ts` cạnh file).

## Task 0 — commit thay đổi đang có sẵn (BE)

Working tree BE đã có thay đổi chưa commit ở `Infrastructure/Services/GeminiAssistantChatModel.cs`, `tests/APCS.Infrastructure.UnitTests/Services/GeminiAssistantChatModelTests.cs`, `docs/ASSISTANT.md` (phân loại lỗi Gemini theo `ApiException.StatusCode` thay vì đọc message). KHÔNG sửa nội dung. Chạy test Infrastructure, xanh thì commit đúng 3 file đó:
`fix: classify gemini rate limit and overload errors by status code`

## BE

### Task 1 — Xoay vòng nhiều Gemini key

- `Infrastructure/Options/AssistantOptions.cs`: thêm `public string[] ApiKeys { get; set; } = [];`. Thêm property `IReadOnlyList<string> EffectiveApiKeys` = các phần tử không rỗng của `ApiKeys` (trim) rồi tới `ApiKey` nếu không rỗng, bỏ trùng, giữ thứ tự. `IsConfigured` = `EffectiveApiKeys.Count > 0`.
- `Infrastructure/DependencyInjection.cs` (PostConfigure `AssistantOptions`, khoảng dòng 149): giữ nguyên fallback hiện có, chỉ fallback khi cả `ApiKey` rỗng **và** `ApiKeys` không có phần tử nào khác rỗng.
- `Infrastructure/Services/GeminiAssistantChatModel.cs`:
  - Thay `Lazy<IChatClient> chatClient` bằng một mảng `Lazy<IChatClient>`, mỗi key một client, tạo bằng `new Client(apiKey: key).AsIChatClient(model)`.
  - Thêm constructor `internal` nhận thêm `Func<string, IChatClient> clientFactory` để test; constructor public gọi nó với factory thật.
  - Một field `int currentKeyIndex` dùng chung (class là singleton), đọc/ghi bằng `Volatile`/`Interlocked`. Request bắt đầu bằng key `currentKeyIndex`.
  - Khi một lần stream lỗi, `updates.Count == 0` và `IsRateLimited(failure)`: nếu trong request này còn key **chưa thử** thì chuyển sang key kế tiếp (vòng tròn), ghi `currentKeyIndex` = key mới, retry **ngay**, không `Task.Delay`, không tính vào `RateLimitRetries`. Log warning chỉ chứa index của key (không bao giờ log key).
  - Khi mọi key đều đã bị 429 trong request này: giữ hành vi cũ (delay `RateLimitRetryDelaySeconds`, tối đa `RateLimitRetries` lần), retry bằng key hiện tại.
  - Lỗi overload (500/503/504): hành vi cũ, không đổi key.
- `docs/ASSISTANT.md`: bảng config thêm dòng `Assistant:ApiKeys` (mảng; env `Assistant__ApiKeys__0`, `Assistant__ApiKeys__1`; gặp 429 thì đổi key ngay).
- Test (`GeminiAssistantChatModelTests.cs`, dùng fake `IChatClient` qua constructor internal): (a) key 1 ném `ClientError` 429 → dùng key 2, không delay (set `RateLimitRetryDelaySeconds = 30` và assert test chạy < 5s), stream thành công; (b) request sau bắt đầu bằng key 2; (c) cả 2 key 429 và `RateLimitRetries = 0` → `Failed("model_unavailable")`; (d) `EffectiveApiKeys` bỏ rỗng/trùng và gộp `ApiKey`.
- Commit: `feat: rotate assistant gemini api keys on rate limit`

### Task 2 — Sự kiện SSE `status` khi chờ retry

- `Application/Abstractions/AI/IAssistantChatModel.cs`: thêm `Retrying` vào `AssistantModelUpdateKind`; thêm `int? RetryInSeconds = null` vào record `AssistantModelUpdate`; factory `public static AssistantModelUpdate Retrying(int seconds)`.
- `GeminiAssistantChatModel`: ngay **trước** mỗi `Task.Delay` (cả nhánh rate limit lẫn overload) `yield return AssistantModelUpdate.Retrying(delaySeconds)`. Không yield khi đổi key (không có delay).
- `Application/Features/Assistant/Common/AssistantStreamEvent.cs`: thêm `public sealed record AssistantStatusEventData(string State, int RetryInSeconds);` và factory `Status(int retryInSeconds)` → `new("status", new AssistantStatusEventData("retrying", retryInSeconds))`.
- `AssistantAgentLoop.RunAsync`: trong vòng `await foreach` gặp `Retrying` thì `yield return AssistantStreamEvent.Status(update.RetryInSeconds ?? 0)`. Không ghi vào metadata.
- `docs/ASSISTANT.md` mục "SSE events": thêm `status` (`{ state: "retrying", retryInSeconds }`).
- Test: agent loop với fake model trả `Retrying(8)` rồi text → stream có event `status` trước `delta`; test model yield `Retrying` trước khi retry overload (dùng `OverloadRetryDelaySeconds = 0`).
- Commit: `feat: stream a retrying status while the assistant waits for the model`

### Task 3 — Nhớ kết quả tool qua các lượt chat

- `AssistantMessageMetadata`: thêm tham số cuối `IReadOnlyList<AssistantToolMemoryData>? ToolMemory = null`. Record mới trong `AssistantStreamEvent.cs`: `public sealed record AssistantToolMemoryData(string Tool, string Result);`.
- `AssistantAgentLoop`: sau mỗi tool chạy **thành công** mà tool có `Kind == AssistantToolKind.Query` và tên khác `search_faq`, lưu `new AssistantToolMemoryData(call.Name, outcome.ModelResultJson cắt còn 800 ký tự bằng AssistantJson.Truncate)`. Tổng `Result` của một message tối đa 2400 ký tự (bỏ các mục vượt). Đưa vào `BuildMetadata()`. Prefetch FAQ không tính.
- `AssistantHistoryMessage`: thêm `string? ToolMemory = null`. `AssistantService.StartChatAsync`: query history select thêm `item.Metadata`; với message role assistant, parse metadata, lấy `toolMemory` (nếu có) serialize lại thành JSON gọn → `ToolMemory`. Parse lỗi → null.
- `AssistantPromptBuilder.Build`: với **3 message assistant gần nhất** có `ToolMemory`, nội dung assistant thành `"{Content}\n\n<tool_memory>\n{ToolMemory}\n</tool_memory>"`. Thêm 1 dòng vào `SystemPrompt` mục Grounding: `- A <tool_memory> block holds data you looked up in earlier turns (ids, names, statuses). Reuse it to resolve follow-ups such as "the second one"; call the tool again only if the data may be stale or is missing.`
- **Không lộ ra FE:** `AssistantService.ToMessageDto` phải bỏ key `toolMemory` khỏi metadata trước khi trả về (parse `JsonNode`, `Remove("toolMemory")`).
- Test: agent loop lưu tool memory cho query tool, không lưu cho `search_faq`/client action/confirmation, cắt độ dài; prompt builder gắn `<tool_memory>` chỉ cho 3 message gần nhất; `GetConversationAsync` không trả `toolMemory`; `StartChatAsync` đọc tool memory từ metadata.
- Commit: `feat: remember assistant query tool results across chat turns`

### Task 4 — Route vào key của answer cache

- `AssistantKnowledgeBase.AnswerKeyAsync`: thêm pathname = `session.Context?.Route` cắt bỏ từ ký tự `?` trở đi, lower-case, null → `""`. Chuỗi hash thành `$"{role}\u001f{pathname}\u001f{normalized}"`.
- Test: cùng câu hỏi, route `/workflows` và `/batches` → 2 key khác nhau; `/workflows?id=1` và `/workflows?id=2` → cùng key.
- Commit: `fix: include the page path in the assistant answer cache key`

### Task 5 — Giảm timeout prefetch

- `AssistantKnowledgeBase.PrefetchTimeout`: `2500` ms → `1200` ms. Sửa `docs/ASSISTANT.md` (mục Latency, "2.5 s timeout" → "1.2 s timeout"). Sửa test nếu có test assert giá trị cũ.
- Commit: `perf: shorten the assistant help article prefetch timeout`

## FE

Làm sau khi toàn bộ BE xanh.

### Task 6 — Không kẹt composer khi stream đứt

- `src/hooks/mutations/use-send-assistant-message.ts` (`streamIntoStore`): sau `await streamAssistantChat(...)` thành công, nếu `useAssistantStore.getState().streamingMessageId !== null` thì `failStreaming({ code: "stream_interrupted", message: "The connection was interrupted. Please try again." })`.
- Test (vitest, mock `streamAssistantChat` resolve mà không phát `done`) → message có `error.code === "stream_interrupted"`, `streamingMessageId === null`.
- Commit: `fix: end the assistant stream when it closes without a done event`

### Task 7 — Chỉ tự cuộn khi user đang ở cuối

- `src/components/commons/assistant/assistant-message-list.tsx`:
  - Dùng `IntersectionObserver` quan sát `endRef` (`rootMargin: "0px 0px 80px 0px"`), lưu `isAtBottom` vào state + ref.
  - Effect theo `messages`: cuộn xuống (`scrollIntoView({ block: "end" })`) chỉ khi `isAtBottomRef.current` là true **hoặc** message cuối cùng là message user vừa được thêm (so sánh `key` của message user cuối với lần trước, xem Task 8).
  - Khi `!isAtBottom` và có message: hiện nút shadcn `Button` (`size="sm"`, `variant="secondary"`, icon `ArrowDown` của `lucide-react`, text "Latest") đặt `absolute` giữa đáy vùng list; click → `scrollIntoView({ block: "end", behavior: "smooth" })`. Bọc `ScrollArea` trong `div` `relative min-h-0 flex-1`. Không sửa `components/ui/scroll-area.tsx`.
- Test: nút hiện khi observer báo không giao nhau; không gọi `scrollIntoView` khi có delta mới mà user không ở cuối (mock `IntersectionObserver` và `Element.prototype.scrollIntoView`).
- Commit: `fix: keep the assistant chat scroll position while the user reads earlier messages`

### Task 8 — Key ổn định cho message

- `src/types/assistant.ts` `AssistantUiMessage`: thêm `key: string`.
- `createMessage` (`assistant-reducer.ts`): `key` = cùng giá trị uuid với `id` lúc tạo. `toAssistantUiMessage` (`assistant-messages.ts`): `key: dto.id`. `renameLastUserMessage` và nhánh `done` chỉ đổi `id`, giữ `key`.
- `assistant-message-list.tsx`: `key={message.key}`.
- Sửa test cũ bị ảnh hưởng; thêm test: sau `conversation` và `done`, `key` không đổi còn `id` đổi.
- Commit: `fix: keep assistant message identity stable when the server assigns ids`

### Task 9 — Giảm re-render

- Tạo `src/components/commons/assistant/assistant-message-error.tsx` (props `error: AssistantError`) chứa đoạn lỗi + chip Retry hiện ở `assistant-message.tsx`, gọi `useAssistantChat()` ở đây. `AssistantMessage` không gọi `useAssistantChat` nữa.
- `AssistantMessage`: thay `useAssistantStore((state) => state.pendingActions)` bằng selector chỉ lấy action của message này, dùng `useShallow` từ `zustand/react/shallow`: `useAssistantStore(useShallow((state) => message.pendingActionIds.map((id) => state.pendingActions[id])))`, render các action khác `undefined`.
- `use-send-assistant-message.ts` `onSuccess`: `invalidateQueries({ queryKey: assistantKeys.conversations(), exact: true })` (chỉ refetch danh sách, không refetch chi tiết hội thoại đang mở).
- Test cũ phải xanh; thêm test cho `AssistantMessageError` (bấm Retry gọi lại tin nhắn user cuối).
- Commit: `perf: limit assistant chat re-renders and refetches`

### Task 10 — Hiện trạng thái retry

- `src/schemas/assistant.ts`: thêm event `status` vào `assistantStreamEventSchema`, data `{ state: z.literal("retrying"), retryInSeconds: z.number() }`; cập nhật type `AssistantStreamEvent` trong `src/types/assistant.ts` theo pattern các event khác.
- `AssistantUiMessage`: thêm `retryInSeconds: number | null` (mặc định `null` ở `createMessage` và `toAssistantUiMessage`).
- Reducer: `status` → set `retryInSeconds`; `delta`, `tool_started`, `done`, `error` → đặt lại `null`.
- `assistant-message.tsx`: khi `isWaiting` và `retryInSeconds !== null` hiển thị `"The assistant is busy, retrying in {n}s…"` thay cho `"Thinking…"` (giữ `Spinner`).
- Test reducer + parser (`assistant-stream.test.ts`) cho event `status`.
- Commit: `feat: show when the assistant is retrying a busy model`

## Task 11 — `Assistant__ApiKeys` dạng một dòng cách nhau bằng `;` (BE, làm sau Task 10)

Giống cách `Cors__AllowedOrigins` đang làm (`API/Program.cs:19` gọi `GetOptionalStringArray`, `Common/Extensions/ConfigurationExtensions.cs:40`).

- `Infrastructure/DependencyInjection.cs`, trong `PostConfigure<AssistantOptions>` (trước đoạn fallback `ApiKey`): nếu `options.ApiKeys` không có phần tử nào khác rỗng thì `options.ApiKeys = configuration.GetOptionalStringArray($"{AssistantOptions.SectionName}:{nameof(AssistantOptions.ApiKeys)}");`. Không viết hàm tách chuỗi mới.
- Kết quả phải hỗ trợ cả 3 dạng: appsettings mảng `"ApiKeys": ["a","b"]`; env index `Assistant__ApiKeys__0=a`, `Assistant__ApiKeys__1=b`; env một dòng `Assistant__ApiKeys=a;b`.
- `docs/ASSISTANT.md` dòng `Assistant:ApiKeys`: ghi dạng env một dòng `Assistant__ApiKeys=key1;key2` (cách nhau bằng `;` như `Cors__AllowedOrigins`).
- Test (`tests/APCS.Infrastructure.UnitTests/Services/AssistantRegistrationTests.cs`, theo pattern file đó): set biến môi trường `Assistant__ApiKeys` = `"a; b"` (nhớ xoá lại trong `finally`/cleanup) → `IOptions<AssistantOptions>.Value.EffectiveApiKeys` là `["a","b"]`; và cấu hình mảng trong memory vẫn hoạt động.
- Commit: `feat: accept semicolon separated assistant api keys from the environment`

## Hoàn tất

1. Chạy lại toàn bộ: BE `dotnet test Capstone.sln`; FE `pnpm test`, `pnpm exec tsc --noEmit`, `pnpm build`.
2. `git status` cả 2 repo phải sạch (không file rác, không file tạm).
3. Ghi báo cáo vào `~/fpt/plans/assistant-chatbot/07-round2-report.md`: với mỗi task 0–11 ghi commit hash, danh sách file sửa, test thêm (tên test), và kết quả lệnh verify (số test pass/fail). Chỗ nào làm khác spec hoặc bỏ qua → ghi rõ lý do. Không ghi "done" cho task chưa xong.
