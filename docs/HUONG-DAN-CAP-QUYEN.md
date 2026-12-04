# Cấp quyền dùng MSTrans

Khi bật tính năng này, MSTrans (iPhone, Android, Windows và Mac) chỉ chạy trên máy được chủ app đồng ý:

Có hai cách vào:

- **Mã mời (nhanh, Phần E):** chủ app tạo mã trong Sheet, gửi qua Zalo. Bản Windows và Mac có ô **Mã mời** để dán mã hoặc cả tin nhắn. iPhone và Android vẫn dùng luồng xin quyền bằng email.
- **Xin bằng email:**

1. Người dùng mở app, nhập **tên** và **email** của họ.
2. App gửi một **mã 6 số** tới email đó. Họ nhập mã vào app, để chứng minh email là của họ.
3. Chủ app nhận email **“MSTrans: … xin quyền dùng app”**, bấm **Xem và duyệt**, rồi bấm **Duyệt** hoặc **Từ chối**.
4. Khi chủ app duyệt, app trên máy đó tự mở. Khi chủ app **thu hồi**, app và bàn phím ngừng dịch ở lần kiểm tra kế tiếp.

“Máy chủ” là một Google Sheet trong tài khoản Google của chủ app. Danh sách người dùng nằm trong Sheet đó, chỉ chủ app mở được. Không cần thuê máy chủ, không tốn tiền.

Chưa làm các bước dưới đây thì app chạy như cũ: Android hỏi mã kích hoạt; iPhone, Windows và Mac không khoá.

---

## Phần A. Tạo máy chủ (làm một lần, khoảng 10 phút)

**Nên dùng tài khoản Google nào?** Email gửi mã cho người dùng đi từ tài khoản này, nên họ sẽ thấy địa chỉ email đó.

- Dùng Gmail của anh là được.
- Muốn giấu email chính, tạo một Gmail riêng cho MSTrans rồi làm các bước bằng Gmail đó. Email duyệt vẫn gửi về email công ty được (bước A7).

**A1.** Vào [sheets.new](https://sheets.new) để tạo một Google Sheet mới. Đặt tên, ví dụ **MSTrans – Quyền dùng**.

**A2.** Trong Sheet, bấm menu **Tiện ích mở rộng › Apps Script**. Một trang soạn mã mở ra.

**A3.** Xoá hết mã mẫu trong ô soạn. Mở file [`server/MSTransAccess.gs`](../server/MSTransAccess.gs) trên GitHub, bấm nút **Copy raw file** (biểu tượng hai tờ giấy). Dán vào ô soạn, rồi bấm biểu tượng **Lưu** (đĩa mềm).

**A4.** Ở thanh trên cùng, chọn hàm **setup** trong ô danh sách, rồi bấm **Chạy**.

- Google hỏi quyền: bấm **Xem xét quyền**, rồi chọn tài khoản của anh.
- Google báo **“Google chưa xác minh ứng dụng này”**. Đây là mã của chính anh, nên an toàn. Bấm **Nâng cao**, rồi **Truy cập … (không an toàn)**, rồi **Cho phép**.
- Chạy xong, Sheet có thêm hai trang: **Thiết bị** và **Cài đặt**.

**A5.** Bấm **Triển khai › Tùy chọn triển khai mới**.

- Bấm bánh răng cạnh “Chọn loại”, rồi chọn **Ứng dụng web**.
- **Thực thi dưới dạng:** chọn **Tôi**.
- **Người có quyền truy cập:** chọn **Bất kỳ ai**. Nếu không có lựa chọn này, xem mục D2.
- Bấm **Triển khai**.

**A6.** Chép **URL ứng dụng web**. Đường link có dạng `https://script.google.com/macros/s/…/exec`.

**A7.** Mở trang **Cài đặt** trong Sheet và kiểm tra ô **Email nhận yêu cầu duyệt**. Mặc định đó là email của tài khoản đang dùng. Muốn nhận yêu cầu ở email công ty, gõ email công ty vào ô này.

## Phần B. Gắn máy chủ vào app

Đường link ở bước A6 không được ghi vào mã nguồn, vì kho mã là công khai. Đường link được cất trong mục bí mật của GitHub:

**B1.** Mở kho mã trên GitHub, vào **Settings › Secrets and variables › Actions**, rồi bấm **New repository secret**.

- **Name:** `MSTRANS_ACCESS_URL`
- **Secret:** dán đường link ở bước A6.
- Bấm **Add secret**.

**B2.** Build lại app. Có thể đẩy một thay đổi lên nhánh, hoặc chạy tay như sau:

- **Android:** vào tab **Actions › Android › Run workflow**.
- **iPhone:** vào tab **Actions › iOS › Run workflow**. Nếu chỉ cần file IPA, bỏ chọn **Upload to TestFlight**.
- **Windows:** vào tab **Actions › Windows › Run workflow**. Bản dựng xong nằm trong mục **Releases** dưới dạng bản nháp (chỉ người có quyền vào kho mới thấy).
- **Mac:** vào tab **Actions › macOS › Run workflow**. Bản dựng xong cũng nằm trong **Releases**, dạng bản nháp.

Bản Windows và Mac dựng trên GitHub tự kiểm tra rằng đường link đã nằm trong app (không in đường link ra nhật ký).

**B3.** Thử trên máy của anh trước:

1. Cài bản mới. App hiện màn **Mở khoá MSTrans** (bản chưa có mã mời thì hiện **Xin quyền dùng MSTrans**).
2. Bấm **Chưa có mã? Xin quyền bằng email**, nhập tên và email, rồi nhập mã nhận được.
3. Anh nhận email duyệt: bấm **Xem và duyệt**, rồi bấm **Duyệt**.
4. App tự mở trong khoảng 15 giây.

Máy của anh cũng cần được duyệt như mọi máy khác.

Có mã mời rồi thì ở B3 bạn cũng có thể tự tạo một mã cho máy mình (Phần E) thay vì nhập email.

**Lưu ý khi cập nhật:**

- Trên Android, mã kích hoạt cũ không dùng nữa. Mọi máy, kể cả máy đã kích hoạt, phải xin quyền một lần sau khi cập nhật.
- Trên iPhone cũng vậy: mọi máy phải xin quyền một lần.
- Windows và Mac: mỗi máy tính xin quyền riêng, như một máy điện thoại. Chủ app thấy trong email duyệt dòng “Windows …” hoặc “macOS …” để biết máy nào đang xin.

## Phần C. Dùng hằng ngày

**Duyệt hoặc từ chối.** Trong email duyệt, bấm **Xem và duyệt**, rồi bấm **Duyệt** hoặc **Từ chối**. Không biết người xin là ai thì bấm **Từ chối**. Cách khác: mở Sheet, trang **Thiết bị**, đổi ô **Trạng thái** của dòng đó.

**Thu hồi.** Có hai cách:

- Mở lại link trong email duyệt, rồi bấm **Thu hồi quyền**.
- Đổi ô **Trạng thái** thành **Thu hồi**.

Máy đó ngừng dịch ở lần kiểm tra kế tiếp:

- khi mở app (mỗi lần app lên màn hình, tối đa mỗi phút một lần);
- khi mở bàn phím (30 phút một lần);
- khi chạy phím tắt “Dịch tin đã sao chép” (30 phút một lần);
- nếu máy không có mạng, app tự khoá khi hết số ngày ở mục **Cài đặt**.

**Cấp lại.** Đổi Trạng thái về **Đã duyệt**, hoặc bấm **Cấp lại quyền** trong link.

**Xoá hẳn.** Xoá cả dòng trong trang **Thiết bị**. Máy đó bị khoá và phải xin lại từ đầu.

**Ghi chú.** Cột **Ghi chú** để anh tự ghi, ví dụ “nhân viên kho”. App không đọc cột này.

**Các ô trong trang Cài đặt:**

- **Key OpenAI / Soniox / Google cấp cho máy được duyệt:** dán key vào đây thì người được duyệt không phải tự dán key.
  - App tự nhận key ở lần kiểm tra kế tiếp, và không hiện key cho người dùng xem.
  - Khi thu hồi hoặc từ chối, key bị xoá khỏi máy đó.
  - Người dùng dán key riêng trong app thì app dùng key của họ.
  - Người rành kỹ thuật vẫn có thể lấy được key từ máy của họ. Vì vậy chỉ cấp key cho người tin cậy, đặt hạn mức chi tiêu trên trang OpenAI, và đổi key mới khi thu hồi một người.
- **Số ngày app chạy tiếp khi không kiểm tra được quyền (1-30):** mặc định 3. Máy đã duyệt nhưng không có mạng vẫn dùng được trong số ngày này, quá hạn thì cần mạng để kiểm tra lại.

## Phần D. Khi có trục trặc

**D1. App báo “Máy chủ cấp quyền chưa mở cho mọi người dùng”.** Bản triển khai chưa để **Bất kỳ ai**. Vào **Triển khai › Quản lý các bản triển khai**, bấm bút chì, sửa **Người có quyền truy cập** thành **Bất kỳ ai**, rồi bấm **Triển khai**.

**D2. Không có lựa chọn “Bất kỳ ai”.** Tài khoản Google Workspace của công ty có thể chặn lựa chọn này. Hai cách xử lý:

- Quản trị viên mở lại trong Admin Console.
- Làm Phần A bằng một Gmail cá nhân, rồi điền email công ty ở ô **Email nhận yêu cầu duyệt**.

**D3. Sửa mã máy chủ mà vẫn giữ đường link cũ.** Sau khi dán mã mới:

1. Vào **Triển khai › Quản lý các bản triển khai**, rồi bấm bút chì.
2. Ở **Phiên bản**, chọn **Phiên bản mới**, rồi bấm **Triển khai**.

Đừng tạo “Tùy chọn triển khai mới”: làm vậy sẽ ra đường link khác, và app đang dùng link cũ sẽ không gọi được.

**D4. Hết lượt gửi email.** Gmail cá nhân gửi được khoảng 100 email mỗi ngày; Google Workspace khoảng 1.500. Mỗi lần xin quyền tốn một email mã, và một email duyệt gửi cho anh. Hết lượt thì app báo “Hôm nay máy chủ đã gửi quá nhiều email”; ngày mai gửi lại được.

**D5. Người dùng không thấy email mã.** Bảo họ xem mục **Thư rác** và **Quảng cáo**. Mã dùng được 15 phút và nhập sai tối đa 5 lần. Quá hạn thì bấm **Gửi lại mã**.

**D6. iPhone: app đã được duyệt mà bàn phím vẫn báo “Chưa có quyền dùng”.** Công cụ cài app đã làm app và bàn phím không dùng chung dữ liệu. Cách sửa:

1. Trong app, vào **Cài đặt › Quyền dùng**, bấm **Chép mã cho bàn phím**.
2. Mở bàn phím MSTrans, bấm **Dán mã quyền**.

Mã này chỉ nằm trong bảng tạm 2 phút, và bàn phím xoá nó khỏi bảng tạm ngay sau khi dán.

**D7. Người khác biết đường link máy chủ thì sao?** Họ chỉ gửi được yêu cầu xin quyền như mọi người, và yêu cầu đó vẫn chờ anh duyệt. Đoán mã mời thì bị chặn: mã 8 ký tự (hơn một nghìn tỉ khả năng), mỗi máy chỉ thử 10 lần một giờ. Chỉ bạn (chủ Sheet) tạo được mã. Mỗi máy có mã bí mật riêng, nên không ai giả làm máy đã được duyệt được. Đường link vẫn được giữ ngoài mã nguồn để bớt yêu cầu rác.

## Phần E. Mời bằng mã (không cần Gmail)

Người bạn đã quen (nhân viên kho, người nhà) không cần gõ email và chờ duyệt: bạn gửi cho họ một **mã mời**, họ dán vào app là dùng được ngay.

**Một lần: cập nhật máy chủ.** Nếu máy chủ đã tạo từ trước, dán mã mới của [`server/MSTransAccess.gs`](../server/MSTransAccess.gs) vào Apps Script (đè lên mã cũ), bấm **Lưu**, rồi triển khai **Phiên bản mới** như mục D3 (giữ nguyên đường link). Sau đó **tải lại trang Sheet** để thấy menu **MSTrans**. Lần đầu bấm menu, Google có thể hỏi quyền như bước A4.

**Tạo mã.**

1. Trong Sheet MSTrans, bấm menu **MSTrans › Tạo mã mời…**.
2. Gõ **Tên người được mời** (ví dụ “Lan – kho”) và **Số máy được dùng** (mặc định 1; người dùng cả điện thoại lẫn máy tính thì chọn 2).
3. Bấm **Tạo mã**, rồi **Chép tin nhắn** và gửi qua Zalo.

Người nhận mở MSTrans, dán mã (dán cả tin nhắn cũng được) vào ô **Mã mời**, bấm **Mở khoá**. Máy đó hiện trong trang **Thiết bị** với trạng thái **Đã duyệt**, tên đúng như bạn đã gõ, và bạn nhận email “… vừa mở khoá app bằng mã mời” kèm nút **Thu hồi**.

**Quản lý mã** ở trang **Mã mời** (mỗi mã một dòng):

- **Huỷ mã:** xoá cả dòng. Máy đã mở bằng mã đó vẫn dùng được; muốn khoá thì thu hồi ở trang **Thiết bị**.
- **Gia hạn:** mã chưa dùng hết hạn sau 7 ngày; sửa ô **Hết hạn** để cho thêm ngày.
- **Thêm máy:** tăng ô **Số máy**.

Mời lại người đã bị thu hồi: tạo mã mới cho họ. Mã cũ không mở lại được máy đã thu hồi.
