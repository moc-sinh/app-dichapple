# MSTrans cho Mac — Checkpoint 04/12/2026

## Là gì

App nằm trên thanh menu, dùng chung lõi dịch với iPhone (`../Shared`: luật dịch, chế độ dịch Sol/Luna, Nghĩa,
Lào/Khmer, Tự động theo đối tác, quyền dùng của chủ app). Mã riêng của Mac ở `Sources/`:

| Tệp | Việc |
|---|---|
| `AppDelegate.swift` | Biểu tượng thanh menu, menu, phím tắt, cửa sổ, kiểm tra quyền dùng 30 phút một lần. |
| `HotKeys.swift` | ⌃⌥D Đọc tin, ⌃⌥S Soạn tin (phím Carbon, không cần quyền Trợ năng để nghe phím). |
| `ChatBox.swift` | Đọc tin đã bôi đen / cả ô chat bằng Trợ năng (Accessibility), không đọc được thì ⌘C; thay bản dịch bằng ⌘A ⌘V rồi đọc lại để kiểm. Không bao giờ gửi. |
| `Translate.swift` | Hai phím: dịch, thay vào ô chat, Nghĩa, Hoàn tác, Sao chép, Thay vào ô chat (khi tắt tự thay). |
| `Popup.swift` | Khung dịch cạnh con trỏ chuột, không lấy bàn phím khỏi ứng dụng chat. |
| `SettingsView.swift` | Cài đặt: Kết nối AI, Khi dịch, Về bạn, Phím tắt và quyền Trợ năng, Quyền dùng. Cùng khoá lưu với iPhone. |
| `TranslatorView.swift` | Cửa sổ dịch: dán/gõ một tin, dịch hai chiều. |
| `AccessView.swift` | Xin quyền dùng (tên, email, mã 6 số, chờ duyệt), chữ giống điện thoại. |
| `MacInfo.swift` | Phiên bản, tên máy gửi cho chủ app ("macOS 15.1.0 · Mac14,2"), cài đặt riêng của Mac, mở khi đăng nhập. |
| `SelfCheck.swift` | `--self-check` (không gọi OpenAI, máy chủ quyền dùng giả) và `--screens <thư mục>` (ảnh giao diện, chữ mẫu). |

`Shared/SharedStore.swift`: trên Mac, cài đặt lưu trong `UserDefaults.standard` (không có bàn phím để chia sẻ App Group).

## Dựng

`.github/workflows/macos.yml`, trên máy Mac Intel của GitHub:

1. Bài thử lõi như bản iPhone (`Tests/Language`, `Tests/Stream`, `Tests/Access`).
2. `xcodegen generate` trong `macos/`, rồi `xcodebuild` Release cho cả chip Apple và Intel, ký ad hoc (không có Developer ID).
3. Kiểm app: hai kiến trúc, chữ ký, `LSUIElement`, đường link quyền dùng có trong app (không in ra).
4. `--self-check`, `--screens` (tải về ở mục Artifacts: `MSTrans-macos-screens`).
5. Zip bằng `ditto` kèm `docs/HUONG-DAN-CAI-MAC.txt`, SHA-256, bản nháp `test-macos-<phiên bản>-<số lượt dựng>` trong Releases.

Phiên bản: `MARKETING_VERSION` trong `project.yml`; số bản = số lượt dựng.

## Đã kiểm (lượt dựng đầu, 04/12/2026)

- Biên dịch đạt ngay lần đầu, không có cảnh báo nào từ `Sources/` hay `Shared/`.
- App 3,1 MB, chạy được trên cả chip Apple (arm64) và Intel (x86_64); chữ ký ad hoc hợp lệ; đường link quyền dùng có trong app.
- `--self-check` trên máy Mac của GitHub (macOS 15.7): 26/26 (câu lệnh dịch, Lào/Khmer, giọng văn, chế độ dịch, khuôn trả lời, đọc dần câu trả lời, nhận biết ngôn ngữ, Tự động theo đối tác, chữ "máy Mac này", phím tắt, quyền dùng với máy chủ giả: xin, nhập mã, chờ, được duyệt kèm key, bị thu hồi).
- Ảnh `--screens`: khung dịch (tin gửi đi có Nghĩa và Hoàn tác; Nghĩa đang kiểm tra; tin đến; thiếu quyền Trợ năng), Cài đặt, Cửa sổ dịch, Xin quyền dùng: hiển thị đúng, chữ tiếng Việt và chữ Trung/Thái đủ dấu.
- Bản nháp đầu: `test-macos-1.0.0-1`.

## Chưa kiểm

- Chạy trên máy Mac thật: quyền Trợ năng, phím tắt, đọc và thay chữ trong Zalo, WhatsApp, WeChat, trình duyệt.
- Dịch thật bằng key OpenAI; luồng duyệt thật với máy chủ của chủ app.
- Không có Developer ID nên macOS hỏi một lần khi mở (Quyền riêng tư & Bảo mật → Vẫn mở), và sau mỗi bản mới phải bật lại quyền Trợ năng.
