# Mac 1.5.0 — Hội thoại: mỗi người nói một màu, đặt được tên — 24/12/2026

- Nhánh đã gộp `29a1e09` (bản gộp bốn nền tảng của phiên điều phối): lõi Swift dùng chung nay có số người nói ổn định
  qua các phiên Soniox (`SpeakerRoster`), tên người nói (`Meeting.speakerNames`, `ConversationModel.nameSpeaker`) và
  prompt `closeAndPrecise`. Bản Mac nhận phần lõi qua gộp; phần nhìn làm ở đây:
- `Theme.swift`: `MS.voiceInks` (8 màu mực cho 8 giọng, sáng/tối, ≥ 5,9:1 trên thẻ và trên nền; kiểm trong
  `SelfCheck.checkLook`), `MS.voice(_:names:)`: theo số, hoặc theo số đầu tiên mang cùng tên (đặt cùng tên cho hai số
  thì là một người, một màu). Không dùng xanh ngọc của người dùng hay đỏ báo lỗi.
- `ConversationWindow.swift`: nhãn người nói (`whoLabel`) tô màu giọng cho chấm và tên; bấm vào nhãn mở popover
  `SpeakerNameForm` (gõ tên, chọn tên đã có, bỏ tên). Biên bản (Tóm tắt) dùng `meeting.who(line)` và màu giọng.
- Ảnh `--screens`: Hội thoại mẫu có "Chị Lý" (Người 2 đã đặt tên); thêm `conversation-5-name-a-voice`,
  `conversation-6-name-a-voice-dark`. **Chưa chạy trên Mac thật**: popover đặt tên mới chỉ thấy qua ảnh.

---

# Mac 1.4.0 — dịch sát chữ, dịch ngược song song, giao diện "Sương" — 23/12/2026

- Chung đợt với Windows 1.17.0; chi tiết luật dịch và Soniox: `../windows/CHECKPOINT.md`.
- `Theme.swift`: bỏ nền giấy sữa. Trung tính mát có chút xanh thương hiệu (nền #F6F8F7 / tối #101412), tiêu đề chữ hệ
  thống đậm vừa (không còn serif), nhãn chữ thường. Mọi cặp chữ/nền trong `SelfCheck.checkLook` ≥ 4,5:1 cả sáng lẫn tối.
- `Popup.swift`, `Translate.swift`: khung dịch tin gửi đi rộng 680, "Bản dịch · {tiếng}" cạnh "Dịch ngược · Tiếng Việt",
  có dòng "Bạn viết"; chữ dịch ngược hiện dần (`Translator.translate(meaningProgress:)`). `TranslatorView.swift`: ô kết
  quả cửa sổ chính cũng hai cột. Cài đặt: "Kiểm tra nghĩa" thành "Dịch ngược để đối chiếu".
- Popup nude trong suốt (yêu cầu 23/12): `MS.popup` #F0E0D3 / tối #2B2420, đục 82% (`MS.popupOpacity`), viền mảnh, ô dịch
  ngược `MS.popupCell`. `Popup.swift`: panel đổi sang không khung (`.borderless`), trong suốt, không bóng; PopupView tự vẽ
  tấm bo góc 12. **Chưa chạy trên Mac thật**: cần thử bấm nút, kéo popup và di chuột trên máy thật. Ảnh `--screens` của
  popup nay chụp trên nền chat mẫu (sáng, tối) để thấy độ trong.
- CI macOS của `224f510`: dựng universal, self-check, 30 ảnh `--screens` (đã soát popup, cửa sổ chính, Hội thoại sáng và
  tối, Cài đặt, Xin quyền). Chưa chạy trên Mac thật, chưa thử với key thật.

---
# Mac 1.3.0 — nút Kiểm tra key, micrô mở lại khi đổi thiết bị — 08/12/2026

- Chung nhánh với Windows 1.14.0 (`claude/desktop-hoithoai`). Chi tiết và việc còn lại: `../windows/DOC-TRUOC-1.14.0.md`.
- `Sources/KeyCheck.swift` + Cài đặt › Hội thoại: nút "Kiểm tra key" cho Soniox (mở `SonioxSession`, nửa giây im lặng)
  và Google (`GoogleVoice.check()`, danh sách giọng). `App/Conversation/AudioIO.swift`: `restartEngine` thử lại 3 lần
  và báo `onInterruption` khi micrô không mở lại được sau khi đổi thiết bị (dùng chung với iPhone).
- **Chưa biên dịch lần nào** (máy Windows không có Swift): GitHub dựng khi đẩy lên. Chưa chạy trên Mac thật.
- Đã hỏi máy chủ Soniox thật: nó nhận key ở tiêu đề `Authorization: Bearer`, nên tin chào không có `api_key` là đúng.

---
# Codex tiếp tục — Windows và Mac 05/12/2026

- Nguồn hiện tại: `D:/Claude/worktrees/mstrans-windows-conversation`, nhánh `codex/mstrans-windows-conversation`. Giữ nguyên worktree checkpoint ban đầu.
- Mac đã có mã mời (dán cả tin nhắn được), email là cách dự phòng. Có kiểm tra phản hồi quyền cũ không ghi đè lần mở khoá mới.
- Đã giới hạn/tuần tự hoá hàng đợi âm thanh, cập nhật giao thức Soniox/OpenAI, thêm hủy thật khi mất quyền và giữ phần chữ cuối khi dừng.
- Có chặn mở mic sau khi đã đóng hộp quyền; chặn kết quả muộn; báo lỗi lưu biên bản; không để tóm tắt cũ tạo lại/xóa đè dữ liệu mới. Phím dịch không tự dán khi không xác nhận đúng ô chat/clipboard.
- Mac build6 (3429b7f) đã qua CI universal arm64+x86_64, chữ ký ad-hoc, 54 tự kiểm, 252 kiểm tra Hội thoại, 5 giao thức, 116 quyền, 1320 streaming. Các sửa vòng đời bổ sung sau build6 đang được kiểm chứng ở lượt cuối.
- Đo offline build6: xử lý180giây âm thanh tổng hợp trong0,074giây;20.000 gói phụ đề trong0,204giây. Đây là đo bộ xử lý tại máy, không phải độ trễ dịch qua mạng/API.
- Trạng thái CI, gói cuối, SHA và nghiệm thu: `D:/Claude/MSTrans-macOS/2026-12-05/VERIFICATION.md`. Luôn xem báo cáo này trước khi cài; các mục Chưa làm cũ bên dưới đã được cập nhật bằng mục hiện tại.
- Chưa nghiệm thu thiết bị Mac thật, micro/loa/chat thật hay API có tính phí. Chưa ký Developer ID/notarize; chưa triển khai Apps Script thật.

---
# MSTrans cho Mac — Checkpoint 05/12/2026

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
| `ConversationWindow.swift` | Hội thoại (macOS 14+): nghe, dịch lời nói, Tôi nói, đọc to, tóm tắt, cuộc họp đã lưu. |
| `Theme.swift` | Bộ giao diện Quiet Luxury: màu (sáng/tối), chữ, thẻ, nút, ô nhập, nút chọn, nhãn trạng thái. |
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

## Hội thoại và giao diện Quiet Luxury (05/12/2026, đã viết, chờ GitHub dựng thử)

Minh hỏi "Chức năng dịch hội thoại đâu", rồi muốn giao diện "thật tinh gọn, đẹp mắt", theo bộ "Vietnam Quiet Luxury"
của Mộc Sinh (`moc-sinh/dnminh`, `src/web/ui/tokens.css`).

- **Giao diện** (`Theme.swift`): nền giấy sữa, thẻ trắng viền mảnh, xanh ngọc (#1F5A43) chỉ cho một nút chính mỗi màn,
  màu chỉ để báo trạng thái và luôn kèm chữ, chữ có chân (New York) chỉ cho tiêu đề trang. Sáng và tối.
  Áp cho khung dịch, Cửa sổ dịch, Xin quyền dùng, Cài đặt (thanh bên: Kết nối AI, Khi dịch, Về bạn, Hội thoại,
  Phím tắt và quyền, Quyền dùng). `--self-check` kiểm độ tương phản AA (4.5:1) của 10 cặp màu ở cả hai chế độ.
- **Hội thoại** (`ConversationWindow.swift`, macOS 14 trở lên, ⌃⌥H hoặc menu "Hội thoại…"): dùng lại lõi iPhone
  `App/Conversation/` (trừ `ConversationView.swift`). Nghe (⌘↩), Tôi nói (giữ nút hoặc phím Space, chạm nhanh để
  giữ), tiếng đối tác, menu ⋯ (cách dịch, đọc to, chủ đề, thuật ngữ, cỡ chữ, tóm tắt, chép / lưu biên bản, cuộc họp
  đã lưu), hiện to, đọc lại. Micro bị chặn: nút mở Cài đặt hệ thống › Quyền riêng tư & Bảo mật › Micro.
  Đóng cửa sổ hoặc mất quyền dùng thì dừng nghe. Key Soniox / Google ở Cài đặt › Hội thoại.
- `MacInfo.onMac` đổi chữ iPhone sang Mac; `project.yml` 1.1.0, thêm `NSMicrophoneUsageDescription` (chữ của iPhone).
- `macos.yml` chạy thêm `Tests/Conversation`; `--screens` chụp thêm Hội thoại (lần đầu, cuộc họp mẫu sáng/tối) và
  Cài đặt từng trang.
- Hướng dẫn cài (`docs/HUONG-DAN-CAI-MAC.txt`) có mục Hội thoại.

**Chưa kiểm:** chưa biên dịch lần nào (máy này không có Swift; GitHub dựng khi đẩy lên). Chưa chạy trên máy Mac thật:
micro, nhận giọng, đọc to, phím Space.

## Tiếp theo

1. Đẩy lên GitHub, sửa lỗi biên dịch nếu có, xem ảnh `--screens`.
2. **Mã mời** thay cho gõ Gmail + mã 6 số (Minh chọn ngày 05/12/2026): chủ app tạo mã trong Google Sheet, người dùng
   dán mã là mở khoá; giữ cách xin bằng email làm đường phụ. Cả bốn app và `server/MSTransAccess.gs`. Chờ Minh duyệt
   bản mô tả trước khi làm.
3. Hội thoại cho Windows (chuyển từ mã Android/iPhone sang C#).
