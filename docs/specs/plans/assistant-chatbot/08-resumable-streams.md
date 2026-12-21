# 08 — Resumable assistant streams (Redis)

Goal: a Podi answer keeps generating when the user closes the bubble, switches chat or reloads the page. When the user comes back: if the turn finished, the full answer shows; if it is still running, the browser re-attaches and keeps streaming from where it left off.

Branches: `feat/podi-resumable-stream` in CAPSTONE_BE (base `merge-version-sc4`) and CAPSTONE_FE (base `merge-version-mc4`).

## Decisions (approved by the user)

- Event buffer lives in **Redis** (the API already requires `Redis:ConnectionString`). No new infrastructure.
- The assistant message row is created when the turn starts and carries its status in `metadata` (jsonb). **No schema migration.**
- The turn itself runs inside the API process. If the API restarts mid-turn the turn is lost and marked `interrupted`.

## Backend contract

### Turn lifecycle

1. `POST /api/assistant/chat` (request body unchanged) validates as today, saves the user message, and creates the assistant message row immediately with empty content and `metadata.status = "streaming"`.
2. It starts the turn on a background runner that is NOT tied to `HttpContext.RequestAborted`. The runner has its own DI scope, its own `CancellationTokenSource`, a hard time limit (`Assistant:TurnTimeoutSeconds`, default 180), and runs the existing `AssistantAgentLoop` with the caller's identity (user id + roles) captured from the request (see "Identity" below).
3. Every `AssistantStreamEvent` the loop yields is appended to the turn's Redis stream. When the turn ends, the row is updated with the final content/metadata and `metadata.status` = `done` | `error` | `stopped` | `interrupted`, and a terminal event is appended (`done`, or `error`; a stop produces `error` with code `assistant.stopped`).
4. The POST response is an SSE stream that reads the turn's Redis stream from the beginning and ends after the terminal event. If the client disconnects, only the reader stops; the turn continues.

### Redis layout

- Key: `{Redis:InstanceName}assistant:turn:{assistantMessageId}` (a Redis Stream). Each entry has fields `type` and `data` (the JSON already sent today).
- `XADD ... MAXLEN ~ 5000`. TTL: set `EXPIRE` 15 min on creation and refresh it on each append; after the terminal event set it to 10 min.
- Cancellation: key `{prefix}assistant:turn:{id}:stop` (or a pub/sub channel) that the runner checks/subscribes to, so Stop works from any API instance.
- StackExchange.Redis does not support blocking `XREAD BLOCK` on the shared multiplexer. Readers use `XRANGE` from the last id, woken by a pub/sub notification channel `{prefix}assistant:turn:{id}:notify` published after each append, with a short fallback poll (about 500 ms) so a lost notification never stalls a reader.
- Register a shared `IConnectionMultiplexer` for the main Redis (follow `MediaStreamDispatcher` / `RedisCacheService` conventions; do not touch redis-media).

### SSE format

Every event now carries an SSE id: `id: <redis entry id>` then `event: <type>` then `data: <json>`. Event types and payloads are unchanged except:

- `conversation` event gains `assistantMessageId` (string, the id of the row created in step 1). It is the first event of every turn.
- New terminal error code `assistant.stopped` ("Stopped.").

### New endpoints

| Method | Path | Behaviour |
|---|---|---|
| GET | `/api/assistant/messages/{messageId}/stream` | Owner only. Accepts `Last-Event-ID` header or `?after=<id>`. Replays entries after that id, then tails live until the terminal event. If the Redis stream no longer exists: 404 ProblemDetails `assistant.stream_not_found` (the client then reloads the conversation). Not rate limited like chat (or a looser limit). |
| POST | `/api/assistant/messages/{messageId}/stop` | Owner only. Signals cancellation; returns 202. 404 if not found, 409 `assistant.not_streaming` if the turn already ended. |

### Conversation detail

`GET /api/assistant/conversations/{id}`: each message DTO gains `status`: `"done" | "streaming" | "error" | "stopped" | "interrupted"` (user messages: `"done"`). A streaming row returns the text saved so far (may be empty).

### Rules that must keep holding

- History sent to the model must skip assistant rows whose status is `streaming`, and the chat endpoint must refuse a new message (409 `assistant.turn_in_progress`) while the conversation already has a streaming turn.
- Startup sweep: any row still `streaming` when the API starts is marked `interrupted` (only rows older than the turn timeout, to stay safe with several instances).
- Existing behaviour (tool memory, action memory, client action states, cached answers, pending actions, rate limit on POST) stays as is.
- Ownership: every new endpoint checks the message belongs to the current user.

### Identity in the background runner

Tools and services read `ICurrentUser`, whose normal implementation reads the HttpContext. The runner must make `ICurrentUser` in its scope return the captured user (id + roles) without HttpContext. Prefer an existing pattern if the codebase already has one for background work; otherwise add a minimal scoped override. A unit or integration test must prove a tool running in the background turn sees the right user and cannot see another user's data.

## Frontend contract

- Streaming state per exchange keeps `assistantMessageId` (from the `conversation` event) and the last SSE `id` seen.
- `detachFromActiveStream()` (hooks/use-assistant-chat.ts) now only aborts the local fetch; it must NOT stop the backend turn. The Stop button calls `POST /messages/{id}/stop`, then the stream ends with `assistant.stopped`, shown as a quiet "Stopped" label (not an error with Retry).
- The selected conversation id persists across reloads (per user, localStorage, same helper style as drafts) so reopening Podi shows the same chat.
- When a conversation is loaded (open bubble, reload, switch back) and its last assistant message has `status: "streaming"`, the client re-attaches via `GET /messages/{id}/stream` with `Last-Event-ID` = last id it has (or none to replay from the start, replacing the partial text), and renders exactly as a live stream. On 404 `stream_not_found` it refetches the conversation.
- Messages with status `interrupted` show "This answer was interrupted." with Retry (latest only). `stopped` shows the partial text with a muted "Stopped" label.
- Closing the bubble keeps the stream attached in the background (the store keeps receiving events); the launcher may show a small busy indicator while a turn streams.
- Switching chats detaches from the old stream; switching back re-attaches.
