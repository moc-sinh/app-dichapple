# MSTrans Windows 1.12.0 — Hội thoại (05/12/2026)

Bản thử cho Windows 10/11 x64, tiếp tục checkpoint15bf8c8. Nguồn mới: `D:/Claude/worktrees/mstrans-windows-conversation`, nhánh `codex/mstrans-windows-conversation`.

- Mở **Hội thoại** từ khay hoặc **Ctrl+Alt+H**. Mở cửa sổ không tự bật mic.
- **Nghe** dịch lời đối tác sang tiếng Việt. **Tôi nói** dịch lượt tiếng Việt của bạn sang tiếng đối tác; giữ/thả nút hoặc Space, hay bấm nhanh để bắt đầu/kết thúc.
- Ba cách nghe: Chính xác, Dịch liền OpenAI, Soniox. Tiếng Lào/Khmer dùng Chính xác; nút Tôi nói bị chặn trước khi mở mic nếu cách dịch không hỗ trợ đầu ra đã chọn.
- Giọng Windows, OpenAI hoặc Google; key riêng Soniox/Google được Windows mã hoá. Nếu không nhập key riêng, dùng key chủ app cấp khi quyền còn hiệu lực.
- Có tóm tắt, chép/xuất biên bản, xem cuộc họp đã lưu, đọc lại và hiện bản dịch cỡ lớn. Lỗi ghi đĩa hiện thông báo để bạn chép/xuất nội dung trước khi đóng.
- Đóng cửa sổ dừng mic và loa, giữ cuộc họp để mở lại. Thu hồi quyền hoặc hủy sẽ chặn kết quả trả muộn.

## Cài và thử

1. Thoát bản MSTrans cũ qua biểu tượng khay; giải nén ZIP thử nghiệm vào thư mục riêng trên ổ D, mở MSTrans.exe.
2. Nếu hiện Mở khoá, dán mã mời. Máy đã được cấp quyền sẽ vào thẳng ứng dụng. Apps Script thật phải được cập nhật theo `docs/HUONG-DAN-CAP-QUYEN.md`, Phần E; bản code máy chủ trong repo đã có mã mời.
3. Mở Hội thoại, chọn Chính xác và tiếng đối tác, bấm Nghe. Thử một câu có giá/số; giữ Tôi nói để trả lời. Thử tóm tắt và mở lại cuộc họp đã lưu.
4. Nếu Windows từ chối mic, bấm mở quyền mic trong cửa sổ hoặc Cài đặt. Giọng Windows chỉ đọc được ngôn ngữ đã cài giọng tương ứng.

## Đã kiểm chứng bằng máy

- Core109/109, WebSocket13/13, mô hình Hội thoại12 kịch bản; kiểm tra WPF/âm thanh/DPAPI không mở thiết bị thật.
- EXE tự kiểm25 mục, ảnh preview cửa sổ và cài đặt. Trạng thái gói cuối và CI ghi tại `D:/Claude/MSTrans-Windows/2026-12-05/VERIFICATION.md`.
- Máy chủ mã mời126 kiểm tra giả lập. Chưa kiểm mã mời trên Apps Script thật.

## Phạm vi thực tế của bản thử

- Phụ đề Dịch liền cập nhật khi đang nói; âm thanh bản dịch phát sau từng lượt. Chưa có khử vọng âm thanh để chạy hai chiều đồng thời.
- Soniox đánh số giọng trong từng lượt kết nối, không xác nhận cùng một người qua nhiều lượt. Nhãn có số lượt để tránh gộp nhầm người trong biên bản.
- Chi phí chỉ tham khảo; phụ đề gốc Dịch liền và Google có thể có phí riêng. Chưa đối chiếu hóa đơn nhà cung cấp.
- Chưa chạy micro/loa thật, dịch có tính phí hoặc mã mời trên máy chủ Google thật; kiểm thử giả không chứng minh chất lượng/độ trễ thực tế.
- Chỉ tiếp tục Windows trong lần này. iPhone/Android/Mac giữ theo nhánh trước, chưa thêm mã mời ở đây.
