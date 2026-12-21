# Spec: Podi assistant chatbot (BE)

- Status: Implemented (example spec distilled from [`docs/ASSISTANT.md`](../ASSISTANT.md), the source of truth for endpoint details)
- Area: `Application/Features/Assistant`, RAG in `Infrastructure/Services`

## Context

Users ask help questions (FAQ) and sellers ask about their own workflows
(runs, batches, usage, subscription). Answers must stream, survive page
reloads and API restarts, and never expose one user's data to another.
Admins get FAQ/navigation only. Repeated FAQ questions must not burn Gemini
embedding quota (see ADR 0001).

## Scope

- In: conversation CRUD, SSE turn streaming with reattach/stop, RAG FAQ
  search tool, read-only user-data tools, prepared actions with
  confirm/reject, topic routing so Podi stays on POD/Podivo topics.
- Out: paid AI actions (e.g. AI-shot quoting), proactive notifications,
  support-ticket handoff, feedback collection.

## Requirements

1. **Endpoints.** `POST /api/assistant/chat` starts a turn (409
   `assistant.turn_in_progress` if one is streaming); `GET
   /api/assistant/messages/{id}/stream` reattaches (`Last-Event-ID` replay,
   404 `assistant.stream_not_found` after buffer expiry); `POST .../stop`
   returns 202 (404 not-owner, 409 `assistant.not_streaming`); conversations
   list/get/delete (soft-delete, background purge); client-action
   `applied|dismissed` persisted; `actions/{id}/confirm|reject`.
2. **Streaming contract.** Events `conversation … done|error` (exactly one
   terminal), each `id: <Redis stream entry>`, `event: <type>`, one
   camelCase JSON `data:` line. Pre-stream failures return `ProblemDetails`;
   later failures arrive as `error` events (`assistant.stopped`,
   `assistant.timeout`, `assistant.interrupted`, model codes).
3. **Resumability.** Turns run in `AssistantTurnWorker` with per-turn
   cancellation (stop, `Assistant:TurnTimeoutSeconds`, shutdown — never
   client disconnect). Events append to a Redis stream
   (`assistant:turn:{id}`, pub/sub notify + 500 ms XRANGE poll fallback);
   final text/status persist before the terminal event.
4. **Tools & roles.** `search_faq` over RAG (faq/policy cached per ADR 0001,
   generation-token invalidation). Seller-only query tools (workflows, run
   progress, batches, usage, subscription). Admin callers never receive
   workflow tools. Every tool executes as the turn owner
   (`ActingUserContext`); ownership checked server-side (OWASP A01).
5. **Safety.** OFF-topic prompts are routed away before answering; prepared
   actions execute only on confirm; nothing logs tokens/PII (OWASP A09).

## Acceptance criteria

- [ ] Second message during streaming → 409; after terminal event → accepted.
- [ ] Reload mid-stream replays from `Last-Event-ID` with no gaps/dupes;
      expired buffer → 404 and the FE reloads the conversation.
- [ ] Stopping keeps partial text with status `stopped`; API restart marks
      stale `streaming` rows `interrupted` at startup.
- [ ] Admin turn can answer FAQ but the model is never offered workflow
      tools; seller tool results contain only the caller's own data.
- [ ] Repeated identical FAQ question within TTL costs zero Gemini calls
      (ADR 0001 cache hit), and an ingest bumps the cache generation.
- [ ] `dotnet test Capstone.sln` green, including assistant turn-runner and
      agent-loop tests.
