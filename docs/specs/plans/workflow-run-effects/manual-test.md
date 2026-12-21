# Workflow Run Effects — Test tay

Nhánh `feat/workflow-run-cinematic` ở cả `CAPSTONE_FE` và `CAPSTONE_BE` (chưa commit). Đánh dấu `[x]` khi pass, ghi chú ngay dưới
dòng nếu fail.

## 0. Setup (1 lệnh)

```bash
~/fpt/scripts/run-effects-stack.sh          # bật docker (pg 5433, redis 6379/6380) + BE 5291 + FE 3001, đợi tới khi READY
```

- Mở link nó in ra: `http://localhost:3001/workflows?id=e256452b-4f45-46c1-b3f3-4a14317d50a3`
- Đăng nhập `seller.guide@example.com` / `Test@12345` (gói Pro + Listing content đã bật trong DB local).
- Dùng **Chrome**, mở DevTools → tab **Network**, lọc `listing-streams|runs`.
- Muốn Gemini **viết listing mới** (để thấy stream chạy chữ) thì trước mỗi lần Run chạy:

  ```bash
  ~/fpt/scripts/new-listing-product.sh      # tạo sản phẩm mới + gán vào workflow "Listing live test"
  ```

  rồi **F5** editor và bấm **Chạy**. Không chạy script thì sản phẩm cũ đã có listing → hiện bản cũ ngay, không stream.
- Gemini free tier dễ 503 / quota: nếu listing fail thì đợi 1 phút rồi chạy lại script.
- Xong: `~/fpt/scripts/run-effects-stack.sh stop` (docker để nguyên; tắt hẳn: `docker stop apcs-local-pg apcs-redis apcs-redis-media`).

Dữ liệu có sẵn: batch **Run Effects E2E**, workflow **Listing live test** (Product input → Listing content), workflow
**Etsy POD pipeline** (9 node, để xem edge/regression).

## 1. Chế độ tập trung khi chạy (không còn toggle — hiệu ứng luôn bật)

- [ ] Toolbar **không còn** switch "Hiệu ứng".
- [ ] Bấm **Chạy** → toolbar trên cùng thu lên, panel trái (thư viện node) và panel phải (cài đặt node) thu lại **có animation**,
      canvas giãn ra; camera canh lại khung sau khi panel thu xong.
- [ ] Góc trên phải canvas có 2 nút: **Hiện bảng điều khiển** và **Dừng**.
- [ ] Bấm **Hiện bảng điều khiển** → toolbar + 2 panel hiện lại, góc phải còn nút **Tập trung vào lần chạy**; bấm nó → thu lại.
- [ ] Bấm **Dừng** (khi run đã tồn tại, ví dụ workflow có video) → run dừng như nút Dừng cũ trên toolbar.
- [ ] Bước cần duyệt / bị lỗi → toolbar + panel **tự hiện lại** để xử lý.
- [ ] Run xong → toolbar + panel hiện lại, camera lùi ra toàn cảnh.
- [ ] DevTools → Rendering → *prefers-reduced-motion: reduce* → chạy lại: không zoom, không thu panel (chế độ cũ).
- [ ] Màn hẹp (~390px): không vỡ layout.
- [ ] Model listing tạm dùng **gemini-3.5-flash-lite** (ô preview không còn hay bị xoá/viết lại do 503).

## 1b. Xem thử hiệu ứng trên chuỗi dài (chạy giả, không gọi BE)

Mở workflow **Effects demo chain** (10 node: Etsy POD pipeline + nhánh Listing) → toolbar bấm **✦ Xem thử**.

- [ ] Toolbar + 2 panel thu lại; HUD có nhãn **XEM THỬ**.
- [ ] Từng node chạy lần lượt theo thứ tự edge; dot xanh lá chạy từ node xong sang node kế; camera lùi nhẹ rồi zoom vào node mới.
- [ ] Sau *Duyệt mock-up*: tách 2 nhánh (Tạo video và Listing content) → 2 dot, 2 node chạy song song, camera khung cả 2.
- [ ] Node Listing content: ô preview gõ dần title / thẻ / mô tả (dữ liệu mẫu "Watercolor Cat Mug").
- [ ] Bấm **Dừng** giữa chừng → dừng ngay, mọi node về trạng thái ban đầu, toolbar/panel hiện lại.
- [ ] Chạy hết → camera lùi toàn cảnh, HUD xanh, ~6 giây sau canvas tự về trạng thái ban đầu.
- [ ] Network: **không** có request `runs` / `listing-streams` nào trong lúc xem thử.
- [ ] Nút **Xem thử** bị khoá khi đang có run thật.

## 2. Edge mới (cả 2 chế độ)

- [ ] Edge là đường cong đi từ **chấm dưới** node trên tới **chấm trên** node dưới, không có mũi tên.
- [ ] Mở **Etsy POD pipeline**: mọi edge hiện đủ, kể cả nhánh ngang/song song, không đường nào xiên lệch khỏi chấm.
- [ ] Kéo node sang trái/phải: edge cong theo, vẫn bám chấm.
- [ ] Nối edge mới từ chấm dưới → node khác: tạo được; click chọn edge → edge đổi màu xanh dương; Delete xoá được; Undo lấy lại.

## 3. Run ở chế độ Hiệu ứng — listing mới (quan trọng nhất)

Chạy `new-listing-product.sh` → F5 → **Chạy**.

- [ ] Network: `GET /api/listing-streams/<uuid>` xuất hiện **trước** `POST …/runs`, body POST có `listingStreamId` cùng uuid.
- [ ] Camera tự zoom vào node **Listing content** (to hơn hẳn), mượt, không giật.
- [ ] Node Listing content có viền xanh sáng nhấp nháy + pill "ĐANG CHẠY".
- [ ] Node chưa tới lượt bị mờ/xám.
- [ ] HUD trên giữa canvas: "Bước x/2 · Listing content · %".
- [ ] Ô **NỘI DUNG LISTING** hiện bên phải node, trạng thái **ĐANG VIẾT**:
  - [ ] Tiêu đề / Mô tả **hiện dần từng chữ** (có con trỏ nháy).
  - [ ] Thẻ hiện dần, bộ đếm `n/13` tăng.
- [ ] Xong: ô chuyển **XONG**, đủ 13 thẻ; node nảy nhẹ một cái.
- [ ] Camera lùi ra thấy toàn workflow; edge Product input → Listing content chuyển **xanh lá**.
- [ ] HUD chuyển xanh "Đã xong tất cả các bước 100%" rồi tự ẩn sau ~4 giây.
- [ ] Ô preview vẫn ở cạnh node sau khi xong (tới lần Run sau / F5).
- [ ] Mở panel Listing content (click node): tiêu đề/mô tả/thẻ khớp với ô preview.
- [ ] Nếu thấy chữ đang viết bị xoá rồi viết lại từ đầu: đó là Gemini quá tải → BE gọi model dự phòng (`reset`), kết quả cuối vẫn đúng. Ghi lại nếu gặp.

## 4. Dot process xanh lá

Dễ thấy nhất trên workflow có nhiều bước liên tiếp (Etsy POD pipeline nếu máy có key ảnh), với Listing live test thì dot chạy
ngay khi run trả về.

- [ ] Khi node nguồn xong: chấm xanh lá chạy dọc edge sang node kế (~1 giây), để lại vệt xanh.
- [ ] Nhánh song song: tách 2 chấm; chấm tới trước mà node đích chưa chạy thì **đứng nhấp nháy ở cửa** node.
- [ ] Mở lại một run đã xong (F5): edge xanh luôn, **không** chạy lại animation.

## 5. Tạm ngừng camera

Trong lúc listing đang viết (mục 3, phải nhanh tay):

- [ ] Kéo hoặc cuộn canvas → camera thôi bám, nút **Theo dõi lần chạy** hiện dưới giữa.
- [ ] Bấm nút → camera quay lại node đang chạy, nút biến mất.

## 7. Listing đã có (không gọi Gemini)

Không chạy script, bấm Chạy lại workflow vừa test.

- [ ] Ô preview hiện **nguyên listing ngay lập tức**, trạng thái XONG, không có hiệu ứng gõ chữ.
- [ ] Network: stream chỉ có event `done` và `end` (tab Network → request listing-streams → EventStream).

## 8. Thử lại listing khi lỗi (nếu gặp)

Khi listing fail (Gemini 503/quota), panel Listing content có nút **Thử lại**.

- [ ] Bấm Thử lại → một `GET /api/listing-streams/<uuid>` mới, body action có `listingStreamId`; ô preview viết lại từ đầu.

## 9. Ảnh design (tuỳ chọn — cần key Ideogram/ảnh trên máy local)

Chạy **Etsy POD pipeline** ở chế độ Hiệu ứng.

- [ ] Ô **THIẾT KẾ** cạnh node Ảnh thiết kế: ô xám nhấp nháy → ảnh hiện dần khi từng design xong, số đếm tăng.
- [ ] Camera đi theo từng bước (lùi nhẹ rồi zoom vào node mới); bước cần duyệt → camera dừng, node sáng vàng; bước lỗi → node rung đỏ.

## 10. Regression + dark mode

- [ ] Không chạy: kéo node, nối/xoá edge, Undo/Redo, Lưu vẫn bình thường.
- [ ] Console DevTools không có lỗi đỏ mới từ trang workflow.
- [ ] Đổi dark mode (menu tài khoản): edge, chấm xanh, HUD, ô preview đều đọc rõ.
- [ ] Đổi ngôn ngữ EN: toggle "Effects", HUD "Step x of y", ô preview "Listing content / Writing / Done".

## Đã biết, chưa sửa

1. HUD đứng 0% suốt lúc listing stream (bước listing không báo %).
2. Minimap góc phải dưới có thể che phần dưới ô preview.
3. Workflow chỉ có listing: Product input vẫn bị mờ lúc stream (run chưa tồn tại trong lúc đó).
4. Batch video run (nhiều design) **không** stream listing — listing do worker nền viết.
