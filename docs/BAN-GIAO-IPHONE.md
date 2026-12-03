# Bàn giao: đưa tính năng Android 1.7.0 sang app iPhone MSTrans

Ngày 03/12/2026. Nhánh `claude/iphone-update-f3f86f` (cắt từ `mstrans/auto-screen-translate`, commit `c77b319`).
**Chưa viết dòng mã nào.** Phiên trước mới đọc tài liệu, đọc mã và hỏi Minh câu đầu tiên; Minh chuyển sang tài khoản khác
trước khi trả lời.

> **Phiên 03/12/2026 làm yêu cầu mới của Minh, chưa đụng tới việc dịch màn hình dưới đây.** iPhone 1.18.0, Android 1.8.0:
> - tiếng Lào và Khmer;
> - Luna dịch tin gửi đi sát nghĩa hơn (viết ghi chú nháp trước bản dịch);
> - chủ app cấp quyền thay mã kích hoạt. Mã ở `server/MSTransAccess.gs` (Apps Script trong Google Sheet của Minh),
>   `Shared/Access.swift`, `App/AccessView.swift`, `core/Access.kt`, `ui/AccessScreen.kt`; hướng dẫn ở
>   `docs/HUONG-DAN-CAP-QUYEN.md`. App chỉ khoá khi secret GitHub `MSTRANS_ACCESS_URL` có đường link máy chủ (Minh tự thêm);
> - nút ↻ trên thanh Dịch của bàn phím (`resetTyping` ở `Keyboard/KeyboardViewController.swift` và `MSTransKeyboard.kt`):
>   Minh hay gõ không ra tiếng Việt trên trình duyệt. Trang web có thể báo mọi ô là một ô (cùng `documentIdentifier`), nên
>   sau ô địa chỉ/email, ô tin nhắn vẫn bị gõ nguyên chữ; nay iPhone đọc lại kiểu ô mỗi khi ô báo thay đổi, và ↻ đọc lại
>   mọi thứ (kiểu ô, chữ quanh con trỏ, chữ Telex đang ghép, phím đang chờ một lần đi ô bị kẹt).
>
> Kiểm tra trên Linux:
> - `swiftc Shared/Config.swift Shared/SharedStore.swift Shared/History.swift Shared/Access.swift Tests/Access/main.swift` (78 kiểm tra);
> - `node server/test/access-test.js` (81 kiểm tra);
> - `bash ci/android-local-check.sh`. Bước biên dịch app có sẵn 132 lỗi ở `screen/*` vì máy cloud không tải được ML Kit; lỗi
>   ở file khác mới là lỗi thật.

## Yêu cầu của Minh (02/12/2026)
"Tôi muốn bạn sử dụng phiên bản hiện tại và cập nhật luôn sang bản cho iphone nhé". Ưu tiên dịch **ngoại tuyến, miễn phí**;
dịch bằng OpenAI tốn phí, chỉ là tùy chọn.

## Việc cần làm theo thứ tự
1. Hỏi Minh (kỹ năng brainstorming, mỗi lần một câu, tiếng Việt dễ hiểu). Câu đã hỏi mà chưa có trả lời:
   "Lần gần nhất anh xem hàng trên Taobao bằng iPhone: đến chỗ nào thì anh cần hiểu chữ Trung, và lúc đó anh muốn bấm vào
   đâu để thấy tiếng Việt?" Kèm dòng: muốn bỏ qua phần hỏi thì cứ nói, phiên sẽ tự chọn.
2. Chốt phạm vi: ngoài dịch màn hình, Android 1.7.0 còn có mã kích hoạt, Cài đặt theo nhóm, nút "Xác nhận kết nối" cho key.
   Minh chưa nói có muốn đưa hết sang iPhone không (đoán là có).
3. Viết thiết kế vào `docs/superpowers/specs/2026-12-02-<chủ đề>-design.md`, Minh duyệt rồi mới viết mã.
4. Viết mã, test, CI iOS xanh, có IPA. Ghi chú bàn giao, báo Minh cách dùng và những gì chưa thử trên iPhone thật.

## Điều Minh đã được báo
iPhone không cho app nào đọc chữ hay vẽ đè lên màn hình app khác, nên không dịch ngay trên Taobao như Android được. Minh phải
làm một thao tác đưa màn hình sang MSTrans (ví dụ chụp màn hình), rồi MSTrans hiện lại màn hình đó với tiếng Việt đúng chỗ chữ Trung.

## Những gì đã tìm hiểu

### Cách đưa màn hình sang MSTrans (để tự cân nhắc, chưa đưa Minh như thực đơn)
- **Nên dùng:** Chạm mặt lưng (Back Tap) hoặc nút Tác vụ gọi một Phím tắt gồm "Chụp ảnh màn hình" + một App Intent mới của
  MSTrans nhận ảnh và mở app hiện kết quả. App **đã có đúng kiểu này**: `App/TranslateIntent.swift` (`TranslateCopiedIntent`,
  "Dịch tin đã sao chép", có `MSTransShortcuts`), Minh đã quen. Không cần thêm target extension mới (AltStore/SideStore với
  Apple ID miễn phí giới hạn số App ID, mỗi extension tốn một).
- Thêm được: nút Chia sẻ trên ảnh chụp (Share Extension: thêm target, thêm App ID), hoặc nút "Dịch ảnh chụp gần nhất" trong app
  (cần quyền Ảnh).
- Không đáng làm: ReplayKit broadcast + Picture-in-Picture (nặng, giới hạn 50 MB, kết quả chỉ là ô nổi nhỏ).
- iPhone có sẵn Live Text → Dịch trong app Ảnh. Cần kiểm xem có Trung → Việt không; giá trị riêng của MSTrans là từ điển mua
  sắm, Thuật ngữ của Minh, giữ nguyên số/giá, nhãn ngắn.

### Công cụ
- Đọc chữ: Vision `VNRecognizeTextRequest`, `recognitionLanguages = ["zh-Hans", "zh-Hant"]`, mức `.accurate`.
- Dịch ngoại tuyến miễn phí: khung Translation của Apple. **Chưa xác minh bằng tài liệu Apple** (phải làm trước khi dựa vào):
  `TranslationSession` gọi bằng mã cần iOS 18 (qua `.translationTask` của SwiftUI); iOS 26 có thêm
  `TranslationSession(installedSource:target:)`; cặp zh-Hans → vi; tải gói ngôn ngữ (`prepareTranslation()`). App đang đặt
  tối thiểu iOS 17.0 (`project.yml`), nên phần dịch này cần `if #available(iOS 18, *)`.
- Lõi Android là Kotlin thuần, chuyển sang Swift được: `android/core/src/main/kotlin/vn/mocsinh/mstrans/core/screen/`
  (khoảng 3.700 dòng: `ScreenTranslator` 488, `CommerceDictionary` 567, `IndustryTerms` 365, `LineStyles` 377, `TextFit` 347,
  `OverlayPlanner` 207, `NumberGuard` 98, `ChineseText` 98, `WordBook` 108, `ScreenBlocks` 42…) và test trong
  `android/core/src/test`. Phần chỉ phục vụ Trợ năng (`ScreenController`, `TreeWalk`, `PaintOrder`, `ScreenFocus`,
  `FrameSignature`) không cần trên iPhone. Bảng Phồn → Giản: `ts_characters.txt` (đã commit).

### Từ điển lớn: không đưa vào bản iPhone được như hiện nay
`zh_vi_words.txt` (2,4 MB) và `han_viet.txt` (82 KB) do `android/tools/dictionary.py` sinh từ từ điển trên máy Minh, cố ý
**không** đưa lên repo (gitignore, điều khoản nguồn do Minh quyết). Chúng chỉ có ở checkout chính
`C:\Users\daong\app-dichapple\android\core\src\main\resources\vn\mocsinh\mstrans\core\screen\`. IPA dựng trên GitHub Actions
của repo công khai, artifact tải được công khai, nên nhét từ điển vào IPA là công bố nó. Bản iPhone phải chạy được khi không
có từ điển lớn; nếu muốn có thì phải hỏi Minh (ví dụ cho nhập file vào app từ máy tính).

### Mã kích hoạt
(03/12/2026: chủ app cấp quyền đã thay mã kích hoạt trên cả hai máy khi có `MSTRANS_ACCESS_URL`, xem trên.) Dùng lại đúng muối và băm của Android (`android/app/.../AppLock.kt`, `core/Activation.kt`) để cùng một mã chạy trên cả hai.
Mã thật không bao giờ vào repo. Giới hạn cần nói thật với Minh: muối và băm nằm công khai trong repo, mã 6 số (1 triệu khả năng)
dò được bằng máy tính trong vài giờ; chỉ chặn được người dùng thường.

### App iPhone hiện tại
- Tab: Dịch, Hội thoại, Lịch sử, Thuật ngữ, Cài đặt (`App/MSTransApp.swift`). Phiên bản 1.17.0.
- Cài đặt là một danh sách dài (`App/SettingsView.swift`: setup, OpenAI, Soniox, Google, outgoing, aboutYou, incoming, Zalo,
  keyboard, data, about). Android 1.7.0 đã chia nhóm, mỗi mục mở trang riêng (`android/app/.../ui/SettingsScreen.kt`).
- Key OpenAI/Soniox/Google lưu qua `Shared/SharedStore.swift`. Xác nhận key của Android: `core/KeyCheck.kt` (chỉ lưu SHA-256
  của key đã xác nhận).

### CI iOS (`.github/workflows/ios.yml`)
Máy Windows không có Swift/Xcode. Test Swift biên dịch bằng `swiftc` các file thuần rồi chạy (xem bước "Language detection
tests"): tách logic ra file Swift thuần, thêm bước test mới giống các bước cũ. Sau đó xcodegen, dựng bản không ký, IPA nằm ở
artifact `MSTrans-ipa`. Chạy bằng tay phải thêm `-f testflight=false` (mặc định đẩy lên TestFlight, cần Minh đồng ý riêng).
Mỗi lần kiểm CI là một lần push: xin Minh đồng ý push.

## Quy tắc của Minh
- Commit: `git -c user.email=337094420+minhdn-del@users.noreply.github.com commit ...`. Không ghi tên model AI hay dòng
  đồng tác giả vào commit, PR, mã.
- Hỏi trước khi push, tải file, sửa cài đặt Windows. Không bao giờ push `backup/truoc-khi-sua-loi-commit`.
- Repo công khai: không đưa bí mật hay mã kích hoạt thật vào.
- Mọi chữ Minh đọc viết tiếng Việt dễ hiểu; trước mỗi bước nói một câu đang làm gì, vì sao. Minh không viết mã.
- Đọc có chọn lọc cho đỡ tốn token: Grep trước khi đọc cả file, không đọc file dữ liệu lớn khi không cần.
