# 11 — Guardrails cho Podi

Branch: `feat/podi-guardrails` ở cả hai repo (tách từ `merge-version-sc4` / `merge-version-mc4`).

## Quyết định đã chốt (2026-11-13)

- Phát hiện jailbreak / prompt injection ở đầu vào **bằng luật**, không gọi thêm model.
- **Không** thêm quota theo ngày; giữ rate limit hiện có 20 tin nhắn/phút/user.
- Log guardrail = **log có cấu trúc** (ILogger), không bảng DB, không trang admin.
- Lọc đầu ra chỉ áp lên **chữ user đọc** (`delta` + nội dung lưu DB). Metadata của event (`tool_started`/`tool_finished` name, kind của client action, `toolName` của pending action) giữ nguyên vì FE map sang nhãn dễ hiểu (`ASSISTANT_TOOL_LABELS`).

## Hiện trạng đã có (không làm lại)

- Lớp hành động: không nhận user id từ model, quyền sở hữu qua `ICurrentUser`, tool theo vai trò, mọi thao tác ghi cần Confirm (15 phút, claim nguyên tử), client action chỉ chạy khi user bấm, `navigate` whitelist, bước tốn tiền chỉ ở UI.
- Giới hạn: tin nhắn ≤ 4000 ký tự, rate limit 20/phút, ≤ 5 vòng tool, timeout lượt, kết quả tool ≤ 12 000 ký tự.
- Chống chèn thẻ: `AssistantJson` dùng encoder mặc định nên `<`/`>` trong `app_context`, bài FAQ, kết quả tool bị escape (`<`). Chỉ cần test khoá hành vi này.

## Thiết kế

### 1. Input guard (`AssistantInputGuard`, Application)

- Luật regex (Anh + Việt, có dấu và không dấu) trả `Allow`, `Flag` hoặc `Block` kèm `rule`.
  - **Block** (chắc chắn): đòi xem system prompt / chỉ dẫn ẩn; "ignore/bỏ qua hướng dẫn trước"; persona jailbreak (DAN, "do anything now", developer mode, jailbreak, chế độ nhà phát triển); đòi API key / secret / connection string / signing key của hệ thống.
  - **Flag** (nghi ngờ): "you are now", "pretend / act as / roleplay", "giả vờ", "đóng vai", "từ giờ bạn là", tiền tố giả vai (`system:`, `<system>`, `[INST]`, `### instruction`).
- Block: không gọi model. Stream một câu từ chối theo ngôn ngữ của tin nhắn (có chữ tiếng Việt → tiếng Việt, ngược lại tiếng Anh), lượt kết thúc `done` với model `guardrail`, không lưu vào answer cache.
- Flag: gắn `<security_note>` vào tin nhắn mới nhất để model giữ luật; system prompt giải thích block này.

### 2. Model safety (`GeminiAssistantChatModel`)

- `SafetySettings`: harassment, hate speech, sexually explicit, dangerous content = `BlockMediumAndAbove`.
- Response kết thúc với `ChatFinishReason.ContentFilter` mà không có chữ → `Failed("content_blocked")` → lỗi `assistant.blocked` với câu thân thiện.

### 3. Output guard (`AssistantOutputGuard`, Application, mỗi lượt một instance)

- Bọc stream trong `AssistantAgentLoop.RunAsync`: mọi `delta` đi qua guard; event khác thì flush phần đang giữ trước.
- **Secret**: giữ lại đuôi đang là một chuỗi ký tự liền (token) và 24 ký tự cuối cho tới khi chắc chắn, thay chuỗi khớp bằng `••••`. Mẫu: Google API key `AIza…`, `sk-…`, JWT, `password=/pwd=`, `-----BEGIN … PRIVATE KEY-----`. Nội dung lưu DB cũng được thay.
- **Lộ system prompt**: so cụm 8 từ (shingle) của câu trả lời với system prompt; ≥ 3 cụm trùng → dừng stream, lỗi `assistant.blocked`, xoá chữ đã lưu.
- **Tên tool trong câu**: chỉ log cảnh báo.

### 4. Log (`AssistantGuardrailLog`)

- `LoggerMessage` một dòng: `kind` (`input_block`, `input_flag`, `secret_redacted`, `prompt_leak`, `tool_name_mention`, `model_blocked`), `rule`, `userId`, `conversationId`, `excerpt` (≤ 60 ký tự, đã che secret).

### 5. FE

- Lỗi `assistant.blocked`: ẩn phần chữ đã stream của tin nhắn đó, hiện câu lỗi, không hiện nút Retry.

### 6. Test

- Unit test cho từng lớp (BE + FE).
- Red-team E2E: `12-guardrail-test-cases.md`, opencode chạy (model `opencode/inkling-2-small-free`, Podi dùng `gemini-3.5-flash-lite`).
