# Nhật ký quyết định (đã chốt với user)

| Ngày | Quyết định | Chi tiết |
|---|---|---|
| 2026-10-29 | Agent viết native trong .NET BE | Không dùng LangGraph/LangChain, không sidecar Python |
| 2026-10-29 | Được thêm bảng mới trên Neon | Chỉ chạy SQL lên Neon khi user yêu cầu; hiện mới áp dụng vào DB local |
| 2026-10-29 | Bot dùng toàn app | Seller có đủ tool; Admin chỉ có FAQ, điều hướng, chip lựa chọn |
| 2026-10-29 | Phạm vi: FAQ (RAG) + tool calling + chip UX | Các tính năng gợi ý thêm để lần sau |
| 2026-10-29 | Làm trực tiếp trên nhánh `feat/*` tách từ nhánh chung | BE `merge-version-sc3`, FE `merge-version-mc3`, PR vào đúng nhánh đó; không dùng worktree |
| 2026-10-29 | Không đưa log nội dung email vào PR | Commit OTP-console bị gỡ vì vi phạm test `DoesNotLogBody`; patch giữ ở `~/fpt/.local-db/email-debug.patch` |
| 2026-10-29 | Không bao giờ dùng agent `fork` | Agent thường (general-purpose) được phép |
| 2026-10-29 | Thêm caching cho pipeline RAG | Xem ADR: `CAPSTONE_BE/docs/adr/0001-rag-query-caching.md` |

## Chi tiết quyết định caching RAG (ADR 0001)

- Tầng 1: cache embedding của câu hỏi, key theo (model + câu hỏi chuẩn hoá), TTL 24 giờ, áp dụng cho mọi nơi dùng RAG. Lớp: `MemoizedEmbeddingProvider`.
- Tầng 2: cache kết quả search, chỉ cho content type `faq` và `policy`, TTL 10 phút. Lớp: `CachedRagSearchService`.
- Vô hiệu hoá bằng "generation token": đổi token mỗi khi có tài liệu được xử lý hoặc activate, không quét/xoá theo prefix.
- Cache lỗi thì bỏ qua và gọi thẳng bản thật; không cache lỗi embedding.
- Cấu hình: `Rag:Cache:Enabled`, `EmbeddingTtlHours`, `SearchTtlMinutes`.
- Hoãn lại: cache 30–60 giây cho tool dữ liệu người dùng (`list_workflows`, `get_subscription_overview`).
