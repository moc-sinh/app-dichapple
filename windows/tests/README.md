# Kiểm thử kèm MSTrans (Windows)

Không bộ nào gọi API thật, dùng key thật hay mở micrô: dịch vụ đều là bản giả trên máy.

- `core/`: 248 bài kiểm thử lõi (net8.0, chạy được cả trên Windows, Linux, macOS).
  Chạy: `dotnet run --project core` → dòng cuối phải là `… passed, 0 failed`.
  Kiểm tra: lời dặn AI giống bản điện thoại (cách nói chuyện tiếng Việt, 3 giọng văn, Thái/Lào/Khmer, số tiền, thuật ngữ),
  chế độ dịch Sol/Luna, dòng "Nghĩa" đến sau bản dịch, key do chủ app cấp, toàn bộ luồng xin quyền dùng,
  "Tự động theo đối tác", cài đặt cũ được giữ khi nâng cấp.
  Hội thoại (`ConversationPartsChecks.cs`, `ConversationPortChecks.cs`, chuyển từ kiểm thử Android): cắt câu theo khoảng lặng,
  phụ đề Dịch liền, cổng không gửi phòng im lặng, cách tính tiền, Soniox (đọc tin, lời chào, bảng thuật ngữ, cắt câu,
  người nói, lọc giọng của chính mình), đọc nhanh mà giữ giọng (1,2× và 1,35×).
  - `Stubs.cs` thay `SecretProtector`/`ShortcutBinding` (phụ thuộc Windows).
- `streaming/`: 10 bài về đường kết nối của Dịch liền và Soniox (xem `streaming/README.md`).
- `conversation/`: 6 tình huống họp từ đầu đến cuối với micrô và dịch vụ giả: Chính xác từng câu (bài kiểm thử của điện thoại),
  chờ phòng ngừng nói mới đọc, hủy giữa chừng, micrô hỏng, Dịch liền, Soniox.
- `audio/` (chỉ Windows): bộ âm thanh thật của Hội thoại (chỉ phát khoảng lặng, không mở micrô) và thẻ Hội thoại trong
  cửa sổ chính thật (phím Space, nút Tôi nói, sang thẻ Đọc tin vẫn giữ micrô và Space lại là gõ chữ, Esc không tắt micrô
  giữa cuộc họp, ẩn hay đóng cửa sổ thì tắt micrô, đóng khi micrô đang mở, mất quyền dùng).
- `align_test.py`: thuật toán ghép các lần đọc hội thoại. Chạy: `python align_test.py`.
- Trong app: `MSTrans.exe --self-check` (đặt `MSTRANS_TEST_MODE=1`) chạy 25 mục, gồm cả đọc chữ trên ảnh (OCR) chỉ có trên Windows,
  rồi ghi kết quả vào `self-check.json`.
