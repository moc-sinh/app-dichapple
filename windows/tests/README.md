# Kiểm thử kèm MSTrans (Windows)

- `core/`: 78 bài kiểm thử lõi của 1.12.0 (net8.0, chạy được cả trên Windows, Linux, macOS; không gọi API thật mà dùng máy chủ giả).
  Chạy: `dotnet run --project core` → dòng cuối phải là `… passed, 0 failed`.
  Kiểm tra: lời dặn AI giống bản điện thoại (cách nói chuyện tiếng Việt, 3 giọng văn, Thái/Lào/Khmer, số tiền, thuật ngữ),
  chế độ dịch Sol/Luna, dòng "Nghĩa" đến sau bản dịch, key do chủ app cấp, toàn bộ luồng xin quyền dùng,
  "Tự động theo đối tác", cài đặt cũ được giữ khi nâng cấp.
  - `Stubs.cs` thay `SecretProtector`/`ShortcutBinding` (phụ thuộc Windows).
- `align_test.py`: thuật toán ghép các lần đọc hội thoại. Chạy: `python align_test.py`.
- Trong app: `MSTrans.exe --self-check` (đặt `MSTRANS_TEST_MODE=1`) chạy 19 mục, gồm cả đọc chữ trên ảnh (OCR) chỉ có trên Windows,
  rồi ghi kết quả vào `self-check.json`.
