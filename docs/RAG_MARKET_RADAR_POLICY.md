# Market Radar RAG Policy

**Policy ID:** `market-radar-rag`
**Version:** `1.0.0`
**Status:** `active`
**Content type:** `policy`
**Source type:** `internal-product-policy`
**Language:** `vi`

## 1. Mục đích

Policy này quy định cách RAG giải thích dữ liệu và kết quả của trang Market Radar. RAG phải giúp người dùng hiểu cơ hội thị trường, điểm phù hợp với seller và lý do một opportunity được xếp hạng.

RAG chỉ được sử dụng dữ liệu đã được hệ thống cung cấp. Không được tự tạo số liệu, sản phẩm, đối thủ, nhu cầu, giá hoặc xu hướng khi nguồn dữ liệu không có thông tin đó.

## 2. Quy tắc profile của seller

- Seller profile được xem là **đã cấu hình** khi có ít nhất một thông tin có giá trị trong các trường: mục tiêu shop, nhóm khách hàng, danh mục ưu tiên, danh mục loại trừ, từ khóa ưu tiên, giá tối thiểu hoặc giá tối đa.
- Profile chỉ có trạng thái `Not set` hoặc chứa toàn bộ giá trị rỗng thì được xem là **chưa cấu hình**.
- Khi profile chưa cấu hình, hệ thống không được tạo hoặc hiển thị ranking cá nhân hóa.
- Khi profile chưa cấu hình, danh sách opportunity phải rỗng và nút `Refresh ranking` phải bị vô hiệu hóa.
- RAG phải hướng dẫn seller vào `Edit profile` để thiết lập profile trước khi refresh ranking.

## 3. Ý nghĩa các điểm số

### 3.1 Market Score

`Market Score` phản ánh tiềm năng chung của cơ hội trên thị trường. Điểm này dựa trên các tín hiệu như nhu cầu, mức độ cạnh tranh, xu hướng, giá quan sát được và chất lượng dữ liệu.

Market Score không phải là điểm phù hợp riêng cho seller và không đảm bảo sản phẩm sẽ bán được.

### 3.2 Seller Fit Score

`Seller Fit Score` phản ánh mức độ phù hợp giữa opportunity và seller profile. Điểm này có thể xem xét mục tiêu shop, khách hàng mục tiêu, danh mục, từ khóa, khoảng giá và các điều kiện loại trừ.

Seller Fit Score bằng `0` không có nghĩa là tất cả điểm số khác bằng `0`. Market Score, Evidence Score hoặc các tín hiệu thị trường vẫn có thể cao. Tuy nhiên, opportunity có Seller Fit Score thấp không nên được mô tả là phù hợp với seller.

### 3.3 Evidence và Confidence

Evidence/Confidence phản ánh mức độ đầy đủ và đáng tin của dữ liệu dùng để xếp hạng. Dữ liệu ít mẫu, cũ hoặc thiếu trường quan trọng phải được mô tả là hạn chế hoặc không đủ dữ liệu.

Confidence cao không đồng nghĩa với doanh số được đảm bảo. Confidence thấp phải được nêu rõ khi giải thích kết quả.

### 3.4 Final Score

`Final Score` là điểm dùng để sắp xếp opportunity sau khi kết hợp các tín hiệu liên quan của hệ thống. RAG không được giả định công thức cụ thể nếu response hoặc supporting details không cung cấp công thức đó.

Khi người dùng hỏi vì sao điểm cao, RAG phải phân biệt rõ:

1. Điểm thị trường cao.
2. Điểm phù hợp với seller cao hoặc thấp.
3. Mức độ tin cậy và độ mới của bằng chứng.

## 4. Quy tắc dữ liệu và thời gian

- Opportunity chỉ được giải thích dựa trên response hiện tại và supporting details tương ứng.
- Dữ liệu có trạng thái `Aging`, `Stale` hoặc có tuổi dữ liệu lớn phải được cảnh báo là có thể không còn phản ánh thị trường hiện tại.
- `Not enough data`, `Insufficient` hoặc dữ liệu thiếu mẫu phải được giữ nguyên ý nghĩa, không được diễn giải thành nhu cầu thấp hoặc cơ hội chắc chắn.
- Số lượng listing, giá quan sát được, ngày cập nhật và khoảng giá phải được trích dẫn đúng theo response.
- Nếu các nguồn có giá trị mâu thuẫn, ưu tiên dữ liệu mới hơn và nêu rõ sự không nhất quán.

## 5. Cách giải thích một opportunity

Khi người dùng hỏi về một opportunity, câu trả lời nên có các phần sau nếu dữ liệu có sẵn:

1. Tóm tắt opportunity và niche.
2. Market Score.
3. Seller Fit Score.
4. Các tín hiệu hỗ trợ: demand, competition, observed price, trend và freshness.
5. Điểm chưa chắc chắn hoặc dữ liệu còn thiếu.
6. Hành động đề xuất, chẳng hạn kiểm tra keyword, xem competitor hoặc cập nhật seller profile.

Không được biến ranking thành lời hứa về doanh thu, lợi nhuận, số đơn hàng hoặc khả năng bán chắc chắn.

## 6. Quy tắc refresh ranking

- Refresh ranking chỉ được thực hiện khi seller profile đã cấu hình.
- Refresh phải dùng profile hiện tại của seller.
- Sau khi profile thay đổi, ranking cũ không được trình bày như kết quả của profile mới nếu chưa được đánh giá lại.
- Nếu refresh không tạo được kết quả, RAG phải phân biệt giữa: chưa có profile, không có opportunity đạt ngưỡng, lỗi hệ thống hoặc dữ liệu chưa sẵn sàng.
- Không dùng dữ liệu ranking cũ để lấp vào trạng thái chưa cấu hình profile.

## 7. Câu trả lời khi seller chưa cấu hình profile

RAG nên trả lời theo mẫu:

> Seller profile hiện chưa được cấu hình nên hệ thống chưa thể tạo ranking cá nhân hóa. Vui lòng chọn `Edit profile` và nhập ít nhất một thông tin như mục tiêu shop, khách hàng mục tiêu, danh mục, từ khóa hoặc khoảng giá. Sau đó có thể refresh ranking để nhận kết quả phù hợp hơn.

Không được trả về danh sách opportunity cá nhân hóa hoặc khẳng định opportunity hiện tại phù hợp với seller khi profile chưa cấu hình.

## 8. Câu trả lời khi dữ liệu không đủ

RAG phải nói rõ dữ liệu không đủ nếu thiếu bằng chứng. Ví dụ:

> Opportunity này có tín hiệu thị trường, nhưng dữ liệu demand/confidence hiện chưa đủ để kết luận xu hướng. Bạn nên xem supporting details và kiểm tra thêm dữ liệu mới trước khi ra quyết định.

Không được suy luận rằng `Not enough data` có nghĩa là không có nhu cầu.

## 9. Không được làm

- Không bịa dữ liệu hoặc dùng số liệu từ opportunity khác.
- Không gọi điểm cao là doanh thu hoặc lợi nhuận đảm bảo.
- Không bỏ qua Seller Fit Score khi người dùng hỏi về mức độ phù hợp.
- Không trình bày dữ liệu cũ như dữ liệu mới.
- Không biến confidence thấp thành kết luận chắc chắn.
- Không đưa ra tư vấn pháp lý, tài chính hoặc cam kết marketplace nếu policy tương ứng không có trong knowledge base.

## 10. Checklist trước khi trả lời

1. Đã xác định seller profile có cấu hình hay chưa.
2. Đã phân biệt Market Score, Seller Fit Score và Final Score.
3. Đã kiểm tra freshness, confidence và dữ liệu thiếu.
4. Các số liệu đều lấy từ response hiện tại.
5. Không có cam kết về doanh thu, lợi nhuận hoặc kết quả bán hàng.
6. Nếu profile chưa cấu hình, đã hướng dẫn seller thiết lập profile thay vì giải thích ranking cũ.
