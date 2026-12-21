# Progress (cập nhật 2026-10-29)

Opencode không chạy được (hết lượt free). Toàn bộ do Claude thực hiện trực tiếp.

## BE `feat/assistant-chatbot` (từ `merge-version-sc3`)
- B1 schema + scaffold, B2 adapter Gemini, B3 service/agent loop, B4 query tools + content type `faq`, B5 tool canvas/điều hướng/xác nhận/chip, B6 API + SSE + rate limit.
- Thêm ngoài plan: caching RAG (ADR 0001) gồm `MemoizedEmbeddingProvider`, `CachedRagSearchService`, `RagCacheKeys`, `RagCacheOptions`.
- B7 coverage filter + `docs/ASSISTANT.md` + `docs/adr/0001-rag-query-caching.md`.
- Test: Application 1305, Infrastructure 415, Api 186 (tất cả xanh). Coverage `Features.Assistant.*` 88,9% dòng / 83,3% nhánh.

## FE `feat/workflow-chatbot` (từ `merge-version-mc3`)
- F0–F6 xong (rule docs, types/api/helpers, store, hooks, 17 component, admin FAQ option, test).
- `pnpm test` 1308 xanh, `tsc` sạch, `eslint` file đã sửa sạch, `pnpm build` thành công.

## Kiểm thử thủ công (DB local + key Gemini miễn phí)
- Đạt: S1 FAQ (đúng "8" + nguồn), S2 từ chối khi không có tài liệu, S3 tiếng Việt, S4 giải thích workflow đang mở, S5 đề xuất canvas patch, caching embedding (câu lặp không gọi lại Gemini), trình duyệt thật: stream SSE 200, tool status, citations, lỗi + chip Retry, nút không đè MiniMap.
- Chưa xác nhận do key Gemini free hết quota giữa chừng: S6 (chip lựa chọn), S7–S11 (xác nhận chạy workflow, hết hạn, double-confirm), S12 (admin cần OTP/2FA), S14–S20.
- Ảnh chụp: `plans/assistant-chatbot/screens/`.

## Việc còn lại
- Chạy lại S6–S20 khi quota Gemini phục hồi (`~/fpt/.local-db/chat.sh` + UI).
- Áp `scripts/sql/assistant-chatbot.sql` lên Neon khi user yêu cầu.
- Chưa push, chưa tạo PR. Chưa ingest FAQ lên môi trường thật.
