# MSTrans Windows 1.13.0 — Hội thoại như bản điện thoại (07/12/2026)

Bản thử cho Windows 10/11 x64, nối tiếp 1.12.0 (build-8). Nguồn: `D:/Claude/worktrees/mstrans-desktop-hoithoai`, nhánh `claude/desktop-hoithoai`.

## Mới

- **Hội thoại là thẻ thứ ba** trong cửa sổ MSTrans, cạnh Đọc tin đến và Soạn tin đi: bấm một lần là sang. Mục Hội thoại… ở khay và **Ctrl+Alt+H** vẫn dùng được, giờ mở cửa sổ chính ở thẻ này. Không còn cửa sổ Hội thoại riêng; cần màn to thì kéo giãn hoặc phóng to cửa sổ.
- **Màn Hội thoại xếp lại theo kiểu điện thoại**: trạng thái micrô và hai menu ở trên; Tiếng đối tác, Cách dịch, Đọc to ở hàng chọn; bản ghi ở giữa; **Nghe** và **Tôi nói** to ở dưới, kèm tên cuộc họp và chi phí. Menu **Cuộc họp**: cuộc họp mới, đã lưu, chủ đề, tóm tắt, chép biên bản, xuất tệp. Menu **Tuỳ chọn**: giọng đọc, dịch lời đối phương, thuật ngữ đông lạnh hoa quả, khoảng ngừng cuối câu, nhật ký tốc độ, cài đặt Hội thoại.
- Sang thẻ Đọc tin hay Soạn tin **không tắt micrô**; thẻ Hội thoại hiện chấm đỏ khi micrô đang bật. Đóng hoặc ẩn cửa sổ thì tắt micrô, giữ cuộc họp. Esc không ẩn cửa sổ khi micrô đang bật. Phím Space chỉ là Tôi nói khi đang ở thẻ Hội thoại.
- **Lõi Hội thoại chuyển theo bản Android**: cắt câu theo khoảng lặng, dịch Chính xác từng câu, chờ phòng ngừng nói mới đọc bản dịch, Dịch liền hiện chữ gốc rồi GPT dịch lại cho chuẩn, Soniox chia người nói và lọc giọng của chính bạn, đọc nhanh mà giữ giọng (1,2× và 1,35×), cổng không gửi lúc phòng im lặng để đỡ tốn tiền.
- Sửa lỗi Soniox: bảng thuật ngữ dài làm lời chào vượt giới hạn và hỏng kết nối; nay dùng model `stt-rt-v6`, tự lùi về `stt-rt-v5` nếu máy chủ từ chối (v5 bị Soniox bỏ ngày 15/12/2026).
- Sửa lỗi Dịch liền: câu không có chữ gốc nên không dịch lại được; nay bật chữ gốc (`gpt-realtime-whisper`). Kết nối Dịch liền và Soniox đóng đúng cách khi dịch vụ kết thúc.

## Cài và thử

1. Thoát MSTrans cũ qua biểu tượng khay; giải nén gói vào thư mục riêng, mở MSTrans.exe. Cài đặt, phím tắt, cuộc họp đã lưu được giữ.
2. Bấm thẻ **Hội thoại**, chọn tiếng đối tác và cách dịch, bấm **Nghe**. Thử một câu có giá/số; giữ **Tôi nói** (hoặc Space) để trả lời.
3. Đang họp, bấm thẻ Đọc tin đến để dịch một tin chat: micrô vẫn bật, thẻ Hội thoại có chấm đỏ. Quay lại thẻ Hội thoại để đọc tiếp.
4. Nếu Windows từ chối micrô, bấm Mở quyền micrô… ngay trong thẻ.

## Đã kiểm chứng bằng máy (07/12/2026)

- Lõi 248/248, đường kết nối Dịch liền và Soniox 10/10, cuộc họp từ đầu đến cuối 6/6 (micrô và dịch vụ giả).
- Âm thanh thật của Windows (chỉ phát khoảng lặng) và thẻ Hội thoại trong cửa sổ chính thật: Space, giữ/chạm Tôi nói, chuyển thẻ, Esc, ẩn/đóng cửa sổ, mất quyền dùng; đạt cả bản Debug và Release. Cố ý làm hỏng 3 chỗ (chặn Esc, ẩn cửa sổ tắt micrô, chuyển thẻ giữ micrô): bài kiểm đều bắt được.
- EXE tự kiểm 25/25, không gửi API, không đọc cài đặt thật. Ảnh xem trước các màn chụp từ app.

## Phạm vi của bản thử

- Chưa chạy micrô/loa thật hay dịch có tính phí; kiểm thử giả không chứng minh chất lượng, độ trễ thực tế.
- Windows chưa khử tiếng vọng: khi máy đọc bản dịch, micrô tạm không nghe phòng.
- Chi phí là ước tính tham khảo, chưa đối chiếu hóa đơn.
- Bản Mac chưa có thẻ Hội thoại (vẫn là cửa sổ riêng). Bản Android còn thiếu hai sửa Soniox v6 và chữ gốc Dịch liền ở trên.
