# Product

<!-- impeccable:product-schema 1 -->

> Ghi chú: bản này viết lúc 3h sáng khi chủ dự án đang ngủ. Mục nào ghi **(giả định)** là phỏng đoán của người viết, chưa được chủ dự án xác nhận; các mục còn lại lấy từ yêu cầu gốc.

## Platform

adaptive

## Stack

delegated: Expo SDK 58 (React Native 0.88, TypeScript), một bộ code cho cả Android và iOS. Lý do chọn: yêu cầu là "vừa Android vừa iOS"; Expo có sẵn phát nhạc nền và tải tệp; kiểm thử được phần lớn ngay trên máy Linux.

## Users

Người nghe nhạc nói tiếng Việt, muốn tìm nhạc, nghe và giữ lại bài hát ngay trong một ứng dụng trên điện thoại. Yêu cầu gốc nhắc tới SoundCloud; xem mục Capabilities and Constraints để biết vì sao nguồn nhạc hiện tại khác. **(giả định)** Trước mắt là chính chủ dự án dùng cá nhân; dùng một tay, thường đeo tai nghe, hay nghe buổi tối hoặc khi đi lại, mạng di động lúc có lúc không.

## Product Purpose

Tìm bài, nghe ngay trong ứng dụng, và tải bài về máy "một cách dễ dàng" để nghe khi không có mạng. Yêu cầu gốc là làm việc này với SoundCloud. Thành công là: từ lúc tìm thấy một bài đến lúc nghe được (hoặc có bản lưu trong máy) chỉ mất một chạm, và giao diện "tinh tế, đẹp mắt, dễ sử dụng".

## Positioning

Một thư viện duy nhất cho nhạc trực tuyến lẫn nhạc đã lưu: bài nào nghệ sĩ cho phép tải thì một chạm là nằm trong máy và nghe được khi mất mạng.

## Operating Context

- Điện thoại Android và iPhone, cầm dọc, một tay.
- Nghe nền khi tắt màn hình, điều khiển từ màn hình khoá và tai nghe.
- Lúc không có mạng: chỉ còn phần "Đã lưu".

## Capabilities and Constraints

- **Không tích hợp SoundCloud.** Điều khoản API của SoundCloud (bản hiệu lực 30/3/2024) cấm ứng dụng bên ngoài lưu nhạc về máy hay cho nghe ngoại tuyến, kể cả với bài người đăng đã bật tải, và cấm làm dịch vụ nghe nhạc thay thế. Đăng ký khoá API còn đòi gói Artist Pro trả phí. Đây là quyết định của người viết sau khi đọc điều khoản, **chưa được chủ dự án xác nhận**.
- Không cào `client_id` từ web, không rip luồng phát của bất kỳ dịch vụ nào.
- Nguồn nhạc hiện dùng, đều không cần khoá:
  - **Audius**: nghe trực tuyến mọi bài công khai; chỉ lưu về máy những bài nghệ sĩ tự bật tải và không kèm điều kiện.
  - **Internet Archive**, bộ sưu tập hãng đĩa mạng (netlabels) có giấy phép Creative Commons: nghe và lưu đều được, luôn hiện giấy phép.
  - **Tệp trong máy**: người dùng tự thêm nhạc mình đã có.
- Jamendo bị loại vì điều khoản API của họ cấm nghe ngoại tuyến.
- Phải ghi nguồn: tên nghệ sĩ, giấy phép, dẫn về trang gốc của bài hoặc album.
- Tên và biểu tượng ứng dụng không dùng thương hiệu của bên nào.
- Giao diện tiếng Việt. Theo chế độ sáng/tối của máy.
- Chưa quyết: có phát hành lên cửa hàng ứng dụng hay chỉ dùng cá nhân.

## Brand Commitments

Chưa có cam kết nào từ chủ dự án. Tên "Dư Âm" là đề xuất của người viết **(giả định)**, đổi được.

## Evidence on Hand

- Dữ liệu trong ứng dụng là dữ liệu thật lấy trực tiếp từ Audius và Internet Archive; không có dữ liệu mẫu tự soạn.
- Không có ảnh bìa, logo hay nội dung nào do chủ dự án cung cấp. Biểu tượng ứng dụng là viên gạch bông do người viết vẽ.

## Product Principles

1. Tìm thấy là nghe được: không bước thừa giữa kết quả tìm kiếm và tiếng nhạc.
2. Nói thật về việc tải: bài nào tải được, bài nào không, và vì sao, luôn hiện rõ.
3. Mất mạng vẫn là một ứng dụng trọn vẹn: phần đã lưu dùng được đầy đủ.
4. Tôn trọng người làm nhạc: luôn ghi tên và dẫn về nguồn.
5. Tiếng Việt tự nhiên, không dịch máy, không thuật ngữ kỹ thuật.

## Accessibility & Inclusion

Chữ theo cỡ chữ hệ thống, vùng chạm tối thiểu 44pt (iOS) / 48dp (Android), tương phản chữ ≥ 4.5:1, tôn trọng cài đặt giảm chuyển động, mọi nút có nhãn cho trình đọc màn hình.
