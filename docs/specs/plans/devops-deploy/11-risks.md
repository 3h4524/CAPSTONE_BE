# 11 — Rủi ro & việc còn mở

| # | Rủi ro | Mức | Xử lý |
|---|---|---|---|
| R1 | **Nhiều BE local cùng nối dev DB**: claim job là atomic (`BatchJobClaims` update có điều kiện) nên không xử lý trùng, nhưng job bị bỏ dở > 5 phút sẽ do máy khác chạy tiếp; API key seller mã hoá bằng key ring của từng máy → máy khác không giải mã được | Trung bình | Không cần tách worker thành service riêng (vẫn là nhiều instance local, không giải quyết gì). Khuyến nghị: team dùng chung 1 dev key ring (`ApiKeys__KeyRingPath`). Đã ghi trong `docs/DEPLOYMENT.md` |
| R2 | 1 VM = single point of failure | Trung bình | Backup 2 nơi + script dựng lại VM idempotent (đã có cho bước chuyển subscription) → RTO ~1 giờ |
| R3 | Hết credit / free account hết hạn giữa chừng | Cao | `09` + nhắc lịch T0+22; theo dõi Cost analysis hằng tuần |
| R4 | Quota/region của Students không có SKU 8 GB | Trung bình | Kiểm tra ở `01` §0 trên **cả 2** subscription trước khi dựng; fallback B2s 4 GB + giảm mem_limit media-worker/postgres-dev + swap 6 GB (chấp nhận render video chậm) |
| R5 | 2 vCPU chậm khi render video + generate song song | Trung bình | `AI_SCENE_CONCURRENCY=1`, cpus 1.5 cho media-worker; chấp nhận chậm cho demo |
| R6 | Schema Neon lệch với entity trong code | Trung bình | Kiểm tra scaffold-diff ở `05` §4.3 trước khi chốt baseline |
| R7 | Flyway chưa hỗ trợ chính thức PG 18 | Thấp | Test ở CI job `migrations`; nếu lỗi → dùng bản Flyway mới nhất hoặc pin pg17 (CI hiện dùng pg18, phải đồng bộ) |
| R8 | Dev DB public trước go-live | Chấp nhận | Ông đã chấp nhận; có SSL + user riêng + DML-only; go-live → Tailscale |
| R9 | Admin TestReports "Run" không chạy trên prod | Thấp | Ghi trong `docs/DEPLOYMENT.md` |
| R10 | Report 4 (SDD) chưa đọc được bản full (>10 MB) — sơ đồ kiến trúc Figure 1 có thể ghi khác | Thấp | Ông tải .docx thủ công → Claude đối chiếu, cập nhật nếu cần |
| R11 | Tài liệu (Report 2) lệch hạ tầng thật | Thấp | Team sửa sau deploy (`08` §D) |

## Việc còn mở (cần ông trả lời khi tới bước đó)

- [ ] SKU + region chốt sau `01` §0.
- [ ] Danh sách bảng seed catalog cho prod (`05` §6.2).
- [ ] R1: có làm cờ tắt background worker cho dev local không.
- [ ] Domain cụ thể.
