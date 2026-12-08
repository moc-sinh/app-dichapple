# MSTrans Windows 1.14.0 và Mac 1.3.0 — kiểm tra key, Hội thoại sát bản điện thoại hơn (08/12/2026)

Nối tiếp Windows 1.13.0 và Mac 1.2.0, nay nằm chung một nhánh `claude/desktop-hoithoai`
(nguồn: `D:/Claude/worktrees/mstrans-desktop-hoithoai`).

## Mới

- **Nút "Kiểm tra key" cho Soniox và Google** (cả Windows và Mac). Windows: Cài đặt › Kết nối AI › Kết nối Hội thoại.
  Mac: Cài đặt › Hội thoại. Dán key, bấm Kiểm tra key, đọc dòng ngay dưới ô:
  - xanh "Key Soniox dùng được." / "Key Google dùng được.";
  - đỏ, nói rõ lý do: key không đúng; key đúng nhưng tài khoản hết tiền hoặc bị giới hạn; Google chưa bật
    Cloud Text-to-Speech API hoặc chưa gắn thanh toán; không có mạng.
  Không cần lưu trước khi thử. Ô để trống thì thử key đã lưu, không có nữa thì thử key do chủ app cấp.
  Soniox được thử bằng đúng đường kết nối của Hội thoại (nửa giây im lặng, gần như không tốn phí); Google được hỏi
  danh sách giọng (miễn phí). Bản điện thoại chưa có nút này.
- **Windows: đổi được Tiếng đối tác khi đang nghe**, như trên điện thoại. "Tự động" đoán sai thì chọn lại, không phải
  Dừng rồi Nghe lại.
- **Windows: một giọng OpenAI bị treo không còn chặn các câu sau.** Giọng không gửi gì trong 30 giây thì bỏ, câu kế
  tiếp vẫn được đọc.
- **Windows: dịch và giọng đọc dùng chung một kết nối HTTP/2**, như bản Android: bốn câu dịch cùng lúc, giọng đọc và
  câu hỏi lại không còn mỗi cái mở một kết nối riêng. Kết nối chết lặng được phát hiện bằng ping.
- **Mac: đổi thiết bị âm thanh giữa chừng** (cắm tai nghe, AirPods tự nối) mà micrô không mở lại được thì app thử lại
  ba lần, trong lúc đó ghi "Tạm dừng: micro đang bận" thay vì vẫn ghi "Đang nghe" trên một micrô không còn nghe.
  (Mã dùng chung với iPhone.)
- Mac: câu báo mất kết nối ghi "bấm Nghe để nghe lại" thay cho "bấm nút tròn" của iPhone.

## Đã kiểm chứng bằng máy (08/12/2026)

- Windows: lõi 248/248, kết nối 17/17 (thêm 7 bài: kiểm tra key Soniox đúng/sai/hết tiền/mất mạng/model cũ/không trả
  lời, key Google, giọng treo, HTTP/2), cuộc họp 6/6, âm thanh và thẻ Hội thoại đạt. App biên dịch 0 lỗi, 0 cảnh báo.
- Máy chủ Soniox thật, key bịa: trả `401` và app báo "Key Soniox không đúng" (`tests/streaming -- --real-wrong-key`).
- Máy chủ Soniox thật nhận key ở tiêu đề `Authorization: Bearer` (cách bản Mac và iPhone gửi): không gửi key ở đâu thì
  nó báo "Missing API key. Provide API key as a header".
- OpenAI và Google trả lời bằng HTTP/2 với cách gọi mới (gọi không kèm key, không tốn phí).
- Sửa một bài kiểm chập chờn có sẵn ("model Soniox cũ"): đọc kết nối trước khi nó kịp mở.

## Chưa kiểm

- **Chưa thử nút Kiểm tra key với một key thật** (đường "dùng được"): chỉ có máy chủ giả. Chủ app bấm thử là biết.
- **Phần Mac chưa biên dịch lần nào**: máy này không có Swift, GitHub dựng khi đẩy nhánh lên.
- Chưa chạy micrô/loa thật, chưa dịch có tính phí trên cả hai bản.

## Còn kém bản điện thoại (chưa làm, xếp theo mức ảnh hưởng)

1. **Windows chưa khử tiếng vọng.** Android nghe phòng ngay cả khi máy đang đọc (Dịch liền, và Soniox khi bật Đọc to);
   Windows thì tạm không nghe, nên ai nói chen lúc máy đọc là mất chữ, và Dịch liền mất kiểu dịch song song. Cần bộ khử
   vọng của Windows (Voice Capture DSP), khoảng 300–500 dòng, phải thử bằng micrô và loa thật.
2. **Mac dùng micrô và loa theo Cài đặt hệ thống**, không ép micrô/loa của máy như điện thoại: đeo AirPods là micrô chỉ
   nghe người đeo, đối tác không nghe được bản dịch. Cần cảnh báo hoặc ô chọn thiết bị.
3. Windows: đường truyền chết lặng (đổi Wi-Fi) chỉ lộ ra khi TCP bỏ cuộc; cần canh "đang gửi tiếng mà không nhận được
   gì". Chưa làm vì phải biết chắc Soniox có trả lời đều khi phòng im lặng, cần một key thật để đo.
4. Windows: cắm micrô khác giữa chừng thì vẫn thu micrô cũ.
5. Windows: màn Hội thoại chưa có cỡ chữ 4 mức, tắt câu gốc, gộp câu liền nhau của một người.
6. Mac: bật khử tiếng vọng làm nhỏ tiếng app khác (Zoom, Teams); chưa có phím Tôi nói toàn cục; ⌘H hoặc ⌘W là dừng nghe.
7. Windows: giọng mặc định là giọng Windows (miễn phí), Android là Marin của OpenAI (tính tiền): chủ app quyết.
