# Windows 1.18.0 — Hội thoại: mỗi người nói một số, một màu, đặt được tên — 24/12/2026

Cùng tính năng với iPhone/Android (commit `8ca7727`, đã gộp vào nhánh này) và Mac 1.5.0; chỉ áp dụng khi nghe bằng Soniox.

- **Số của cuộc họp** (`Conversation/Soniox.cs` `SpeakerRoster`, dùng trong `ConversationModel.Soniox.cs`): Soniox đánh
  số giọng lại từ 1 ở mỗi phiên, nên sau khi rớt mạng hoặc bấm Nghe lại, "Người 1" có thể là người khác. Nay cuộc họp
  giữ số riêng: một giọng giữ số suốt phiên của nó, giọng của phiên mới nhận số kế tiếp chưa ai dùng (một người có thể
  có hai số, hai người không bao giờ chung một số). Lời của chính người dùng được lọc ra trước rồi mới đánh số. Mở lại
  cuộc họp cũ thì đếm tiếp từ số lớn nhất đã có.
- **Tên** (`Meeting.SpeakerNames`, `NameOf`, `Who`, `CleanName`; `ConversationModel.NameSpeaker`): người dùng đặt tên
  cho một số; tên lưu cùng cuộc họp (khoá JSON `speakerNames`, như bản Swift), hiện trên màn hình và trong biên bản
  ("Anh Vương · 中文"). Tên được làm sạch (một dòng, bỏ `<>"&:→`, tối đa 24 ký tự) vì nó đi vào prompt. GPT nhận
  "Người 2 (Anh Vương)" (`SpokenContext.SpeakerOf`) và được dặn "cùng tên là cùng một người"; lệnh tóm tắt cũng vậy.
- **Màu và ô đặt tên** (`Conversation/VoicePalette.cs`, `ConversationView.cs` `BuildEntry`, `OpenNameForm`,
  `BuildNameForm`): tám màu mực (cùng bảng với Mac, đều ≥ 4,5:1 trên nền trắng), màu đầu là cam đất của đối tác, không
  dùng xanh ngọc của "Tôi" hay đỏ báo lỗi. Hai số cùng tên dùng chung màu của số nhỏ hơn. Bấm vào tên ở đầu câu mở một
  ô nhỏ: gõ tên (Enter lưu, Esc bỏ), chọn lại một tên đã có, hoặc "Bỏ tên". Đổi tên thì các thẻ lời nói được vẽ lại.
- **Kiểm tra**: core 312 (thêm số người nói, tên, màu), conversation 11 (thêm kịch bản nghe hai lượt: giọng lượt sau
  nhận số 2, tên giữ nguyên, biên bản ghi tên), streaming 17. Ảnh `tools/preview` dưới Wine: `conversation-1-meeting`,
  `conversation-2-wide`, `conversation-name-a-voice`; CI Windows của `43bd38f` qua (EXE 25/25), ảnh Windows thật đã
  soát. Đường bấm thật đã thử một lần dưới Wine bằng đoạn dò tạm trong `tools/preview` (không giữ lại): bấm vào tên →
  Popup mở, ô gõ nhận tiêu điểm, Enter lưu tên đã làm sạch và các thẻ vẽ lại, Esc đóng mà không đổi gì. Chỉ đổi tên thì
  người đang cuộn lên đọc không bị kéo xuống và không hiện nút "có lời mới". Chưa kiểm: chuột và bàn phím thật trên
  Windows (vị trí Popup cạnh tên), Soniox thật với nhiều người nói.

---

# Windows 1.17.0 + Mac 1.4.0: dịch sát chữ, dịch ngược song song, giao diện "Sương" — 23/12/2026

- **Luật dịch** (`TranslationRules.CloseAndPrecise`, `AssistantClient`, `SpokenTranslator`; bản Swift: `Shared/Translator.swift`
  `Prompt.precision`): bám sát chữ người viết (không thêm, không bớt, không viết lại cho hay), trong khuôn đó chọn từ
  chuẩn xác như người bản ngữ học cao (mức IELTS 9.0), không dịch từng chữ máy móc. Dịch ngược làm từ bản dịch, theo
  từng cụm, để lộ đúng chỗ lệch nghĩa. Luật Swift dùng chung nên bàn phím iPhone cũng nhận ở bản dựng sau; Android chưa đổi.
- **24/12, một bộ luật cho bốn nền tảng**: phiên điều phối (được người dùng giao quyết việc gộp) giữ prompt dịch của
  nhánh iPhone/Android trong `Shared/Translator.swift` (`closeAndPrecise`: cùng ý sát chữ + từ chuẩn IELTS 9.0) và giữ
  câu lệnh dịch ngược của nhánh này. Windows đã chuyển theo đúng câu chữ đó (`TranslationRules.CloseAndPrecise`,
  `Register`; bỏ `Precision`), đặt sau phần đầu dùng chung nên bộ nhớ đệm prompt của OpenAI vẫn dùng được. Trong lúc chờ
  gộp, nhánh này không sửa `Shared/Translator.swift` và `App/Conversation/`.
- **Dịch ngược song song**: popup (`QuickResultWindow`) và ô kết quả cửa sổ chính (`MeaningPane`, `ArrangeResult`) đặt
  "Bản dịch · {tiếng}" cạnh "Dịch ngược · Tiếng Việt" khi đủ rộng, xếp dưới khi hẹp; chữ dịch ngược hiện dần khi đang
  viết (`AssistantResult.MeaningLive`). Cài đặt: "Kiểm tra nghĩa" đổi thành "Dịch ngược để đối chiếu".
- **Popup nude trong suốt** (yêu cầu 23/12): tấm popup màu nude #F0E0D3 đục 82% (`PopupBrush`; Mac: `MS.popup`,
  `MS.popupOpacity`), khung chat bên dưới vẫn hiện qua. Chữ trên popup chỉ dùng hai tông mực (≥ 5:1 kể cả khi bên dưới
  là chat nền tối); ô dịch ngược là một ô sáng hơn (`PopupCellBrush`). Bóng đổ chỉ ở ngoài tấm (`ShadowLayer`). Mac:
  panel không khung, không bóng, tự vẽ góc bo và viền mảnh. Muốn trong hơn hay đục hơn: đổi một con số đó.
- **Chữ Hán một phông** (`TextLanguage.cs`, `TextScript.cs`): WPF chọn phông chữ Hán theo ngôn ngữ của phần tử; trước
  đây app không báo nên câu tiếng Trung bị vẽ nửa phông Nhật nửa phông Trung (đậm nhạt lẫn lộn ở chữ đậm, thấy trên ảnh
  CI Hội thoại). Nay popup, hai ô cửa sổ chính và từng dòng Hội thoại báo `zh-Hans` / `zh-Hant` / `ja` / `ko` theo chữ.
- **Giao diện** (`App.xaml`): bỏ nền giấy sữa. Nền #F6F8F7, thẻ trắng, mực #18201C, xanh ngọc #1F5A43, cam đất cho lời
  đối tác; nhãn chữ thường, biểu tượng Segoe Fluent. Cửa sổ chính bỏ khung lồng khung, hai ô tự cao theo cửa sổ
  (`FitBoxes`); từ 24/12 mỗi ô luôn hiện trọn dòng chữ (không còn nửa dòng ở mép dưới), và ô nào thừa dòng trống thì
  nhường cho ô kia khi chữ bên đó không vừa (tin dài bên trên bản dịch ngắn, hoặc ngược lại; tối thiểu hai dòng). Hội thoại: nhãn trạng thái đổi màu theo nghĩa, lời đối tác không còn thẻ trong thẻ.
- **Soniox** (`Conversation/Soniox.cs`, bản Swift `App/Conversation/SonioxTranslation.swift`, theo tài liệu
  docs.soniox.com mục Context): `general` chỉ còn nhãn ngắn (bối cảnh, ngành, chủ đề ≤ 80 ký tự); chủ đề dài và hồ sơ
  người dùng sang `text`; `terms` và `translation_terms` dùng dạng người ta thật sự nói ("cấp đông rời (IQF)" thành
  "cấp đông rời" và "IQF"), bỏ mục chỉ có số.
- **Đối chiếu tài liệu 23–24/12** (đọc docs.soniox.com và developers.openai.com, chưa thử bằng khoá thật): Soniox
  `stt-rt-v6` vẫn là model hiện hành (v5 bị gỡ 1/2/2027), khoá gửi qua header (trường `api_key` trong tin cấu hình bị
  từ chối từ 15/1/2027: app không dùng), keepalive, finalize, tự nối lại đều đã đúng; các nút
  `endpoint_latency_adjustment_level` / `endpoint_sensitivity` vẫn không dùng (câu vụn hơn, tách người nói kém hơn).
  OpenAI: `gpt-6.1-sol` và `gpt-6-luna` còn dùng được, cache prompt tự động từ 1.024 token, sống 30 phút; cách xếp
  "luật chung → thuật ngữ → luật theo chiều dịch" đã đúng nên không thêm tham số. **Lưu ý khi lên `gpt-6.2-sol`** (bản
  Sol mới, cùng giá): từ GPT-6.2, `instructions` được nối SAU `input` nên không còn được cache; khi đổi model phải
  chuyển phần luật vào một developer message ở đầu `input`. Chưa đổi model: đó là quyết định của chủ app, cho cả bốn
  nền tảng.
- Kiểm tra (24/12): core 297. Trước đó: core 294, streaming 17, conversation 10 (máy Linux, .NET 8); CI Windows của `dba013e` qua (EXE 25/25). Ảnh `tools/preview` dựng dưới Wine đã soát:
  popup 12 ảnh (trên nền chat mẫu sáng và tối), cửa sổ chính 6 ảnh, Hội thoại, Cài đặt, Xin quyền. Bản Swift: Stream 1329, StreamLinux 36, Hội thoại 323
  và mô phỏng; CI macOS của `224f510` qua (dựng, self-check, ảnh).
- Chưa kiểm: key OpenAI/Soniox thật (chất lượng dịch và ngữ cảnh Soniox chỉ kiểm theo tài liệu và kiểm thử ngoại tuyến),
  micrô/loa thật, Windows thật (ảnh dựng bằng Wine với phông thay thế), Mac thật.

---
# Windows 1.15.0: Hội thoại nghe thẳng tiếng máy tính (cuộc gọi, video) — 08/12/2026

- Ô "Nguồn nghe" (Micrô / Máy tính) trên `ConversationView`; lưu ở `AppSettings.ConversationSource`,
  `ConversationOptions.Source`, khoá khi đang nghe như Cách dịch.
- `ComputerSound.cs` (mới): WASAPI loopback 24 kHz. Trước hết xin tiếng máy tính trừ tiến trình MSTrans
  (`ActivateAudioInterfaceAsync`, `VAD\Process_Loopback`, EXCLUDE_TARGET_PROCESS_TREE); không được thì lấy cả hỗn hợp
  loa mặc định và theo loa khi đổi. `SilenceClock`: Windows không gửi gì khi không ai phát, app chèn khoảng lặng.
- `WindowsConversationAudio`: nguồn Máy tính mở thêm micrô cho lượt Tôi nói (`SetTalking`, 0,3 giây trước lúc bấm);
  `CancelsEcho`/`LeavesOwnVoiceOut` đúng khi tiếng MSTrans được bỏ ra. Model: không tắt nghe lúc máy đọc, Dịch liền
  phát giọng song song, lời mình vẫn chờ hết lượt (micrô không khử vọng), `TalkProblem` khi thiếu micrô.
- Kiểm tra: core 248, streaming 17, conversation 8, audio, EXE 25/25 (bản 1.15.0). Thu thật trên máy này bằng tiếng
  tút −60 dB: tiến trình khác nghe được, tiếng của mình không lọt. Chi tiết, giới hạn, việc chưa kiểm: `DOC-TRUOC-1.15.0.md`.
- Chưa kiểm: một cuộc gọi thật có key; Windows 10; máy không loa/micrô. Chưa đẩy lúc ghi.

---
# Windows 1.14.0 + Mac 1.3.0: một nhánh, nút Kiểm tra key, Hội thoại sát điện thoại hơn — 08/12/2026

- Nhánh Mac (`claude/mac-hoithoai-tab`, 1.2.0) đã gộp vào `claude/desktop-hoithoai` (`aa6dd54`): hai bản máy tính nay
  chung một nhánh. Đã commit trên máy, chưa đẩy.
- Mới: `Conversation/KeyCheck.cs` (Soniox qua đúng `SonioxSession`, Google qua `GoogleVoice.CheckAsync`), nút
  "Kiểm tra key" trong `SettingsWindow.cs`; bản Mac: `macos/Sources/KeyCheck.swift`, `SettingsView.swift`.
  Windows: đổi Tiếng đối tác khi đang nghe, giọng OpenAI treo 30 s thì bỏ (`SpeechServices.VoicePatience`),
  HTTP/2 (`ConversationHttp.Create`). Mac/iPhone: `AudioIO.restartEngine` thử lại và báo khi micrô không mở lại được.
- Kiểm tra: core 248, streaming 17, conversation 6, audio, EXE 25/25 (bản 1.14.0). Soniox thật với key bịa: 401.
  Soniox thật nhận key ở tiêu đề Bearer (bản Swift không gửi `api_key` trong tin chào là đúng).
- So sánh với điện thoại và việc còn lại (khử tiếng vọng Windows, chọn micrô/loa Mac…): `DOC-TRUOC-1.14.0.md`.
- Chưa kiểm: nút Kiểm tra key với key thật; phần Swift chưa biên dịch (chờ GitHub); micrô/loa thật.

---
# Hội thoại như bản điện thoại + thẻ Hội thoại — Windows 1.13.0 — 07/12/2026

- Nguồn: `D:/Claude/worktrees/mstrans-desktop-hoithoai`, nhánh `claude/desktop-hoithoai` (từ `180952e`). Chưa commit, chưa đẩy lúc ghi.
- Lõi Hội thoại chuyển theo Android (Chính xác từng câu, chờ phòng ngừng nói, Dịch liền có chữ gốc `gpt-realtime-whisper`,
  Soniox `stt-rt-v6` lùi về v5, lọc giọng mình, đọc nhanh giữ giọng). Lỗi đã sửa: lời chào Soniox bị mã hoá chữ (vượt
  giới hạn), bắt tay đóng WebSocket.
- Giao diện: `ConversationWindow` thành `ConversationView`, thẻ thứ ba của `MainWindow` (khay, Ctrl+Alt+H mở thẻ này).
  Sang thẻ khác giữ micrô (chấm đỏ trên thẻ); ẩn/đóng cửa sổ tắt micrô; Esc không ẩn khi micrô bật. Ảnh trước/sau:
  trang duyệt "Duyệt thẻ Hội thoại" (artifact riêng tư của chủ).
- Kiểm tra: core 248, streaming 10, conversation 6, audio + thẻ Hội thoại (cửa sổ chính thật, có thử làm hỏng), EXE 25.
  Chi tiết dùng/giới hạn ở `DOC-TRUOC-1.13.0-HOI-THOAI.md`.
- Còn lại ngoài Windows: Android vẫn `stt-rt-v5`/`v4` (v5 bị bỏ 15/12/2026) và chưa bật chữ gốc Dịch liền; Mac chưa có thẻ.

---
# Tiếp tục bằng Codex — Hội thoại Windows 05/12/2026

- Source mới trên ổ D: `D:/Claude/worktrees/mstrans-windows-conversation`, nhánh `codex/mstrans-windows-conversation`, nối từ15bf8c8. Worktree checkpoint gốc được giữ nguyên.
- Đã ghép model Hội thoại, phiên OpenAI/Soniox, âm thanh WinMM/SAPI, cửa sổ Quiet Luxury, Ctrl+Alt+H/khay và key Soniox/Google. Các mục Chưa làm của checkpoint cũ bên dưới được thay bằng trạng thái mới này.
- Có biên bản/tóm tắt/xuất tệp/đọc lại, ngừng khi mất quyền, hủy kết quả muộn và thông báo lỗi đĩa. Chi tiết dùng/giới hạn ở `DOC-TRUOC-1.12.0-HOI-THOAI.md`.
- Kiểm tra offline: core109, streaming13, model12 kịch bản và WPF/âm thanh/DPAPI đều qua. Self-check hiện25 mục; workflow chạy cả4 bộ kiểm tra.
- Gói EXE có cấu hình quyền, SHA-256 và trạng thái CI cuối được ghi ở `D:/Claude/MSTrans-Windows/2026-12-05/VERIFICATION.md`; luôn xem tệp này trước khi cài.
- Chưa có nghiệm thu micro/loa thật, dịch trả phí, hay Apps Script mã mời thật. Không suy ra đã nghiệm thu từ CI.

---
# MSTrans 1.12 — Hội thoại (đang làm) — Checkpoint 05/12/2026

- Nhánh `claude/peaceful-sammet-b115c1`, dựng trên đầu PR #4 (`561c57e`).
- **Đã có lõi Hội thoại, phần 1** (`src/TransLinguaWindows/Conversation/`, không dùng WPF, chuyển từ lõi Android):
  `Pcm.cs` (âm thanh 24 kHz, WAV), `SpeechSegmenter.cs` (cắt câu theo khoảng lặng), `TranscriptFilter.cs`
  (lọc chữ ma, chống tiếng vọng, nhật ký tốc độ), `ConversationLanguage.cs`, `Meeting.cs` (biên bản, lưu từng cuộc họp
  một file JSON, ước tính chi phí), `Trade.cs` (81 thuật ngữ ngành), `SpeechServices.cs` (OpenAI nhận giọng và đọc to,
  bộ nhớ giọng), `GoogleVoice.cs` (giọng Google Chirp 3 HD).
- `tests/core` biên dịch cả thư mục này; 78/78 bài cũ vẫn qua. App WPF biên dịch được.
- **Chưa làm:** Dịch liền (`LiveSession`), Soniox, câu lệnh dịch lời nói và tóm tắt, `ConversationModel`, micro/loa
  (winmm), giọng Windows (SAPI), cửa sổ Hội thoại, phím tắt Ctrl+Alt+H và mục khay, key Soniox/Google trong Cài đặt,
  bài thử mới, ảnh preview, self-check (đổi số 19 ở cả `RuntimeSelfCheck.cs` và `windows.yml`).
- Key Soniox/Google do chủ app cấp: `AccessService.cs` mới chỉ giữ key OpenAI; phiên mã mời đang sửa file này, đã hỏi
  phiên gốc, chưa có trả lời.

# MSTrans 1.12 — Checkpoint 05/12/2026

## Trạng thái

- **Mã Windows nay nằm trong kho `moc-sinh/app-dichapple`, thư mục `windows/`**, cùng kho với iPhone, Android và bản Mac (`macos/`). Dựng và kiểm trên GitHub bằng `.github/workflows/windows.yml`; mỗi lần dựng để lại một bản nháp `test-windows-<phiên bản>-<số lượt dựng>` trong Releases (không công khai).
- **1.12.0 lấy theo bản iPhone/Android:**
  - Luật dịch của điện thoại (`TranslationRules.cs`): cách nói của chat tiếng Việt (ai là anh/em, nhé/ạ, chưa, 2tr5, thứ 6…), văn phong theo ngôn ngữ đích, tiếng Lào và Khmer, giọng văn (Lịch sự / Trang trọng / Thân mật), "Về bạn" (giới tính, xưng hô, công việc, thuật ngữ riêng).
  - Chế độ dịch: Chuẩn nhất (GPT-6.1 Sol, suy nghĩ `low`) hoặc Nhanh (GPT-6 Luna); câu trả lời theo khuôn JSON, nhận dần (streaming).
  - Dòng "Nghĩa" (dịch ngược) dưới bản dịch tin gửi đi; "Hoàn tác" trả lại câu tiếng Việt vào ô chat.
  - "Tự động theo đối tác": dịch sang tiếng đối tác đang viết.
  - Khoá quyền dùng của chủ app (cùng máy chủ Google Sheet với điện thoại, `AccessService.cs`), cửa sổ Mở khoá MSTrans; key do chủ app cấp kèm quyền.
  - Mã mời (05/12/2026): ô "Mã mời" là màn đầu, xin bằng email nằm sau link nhỏ. Máy chủ: menu MSTrans › Tạo mã mời…, trang "Mã mời", việc `redeem`. Bản thiết kế `docs/superpowers/specs/2026-12-05-ma-moi-design.md`. Chủ app phải dán `server/MSTransAccess.gs` mới và triển khai "Phiên bản mới". iPhone, Android, Mac chưa làm.
- **Giao diện "Vietnam Quiet Luxury" của Mộc Sinh (05/12/2026)**, như bản Mac (`moc-sinh/dnminh`, `tokens.css`):
  - `App.xaml`: nền giấy sữa #F7F4EE, thẻ trắng viền mảnh, chữ mực #1F1E1B, xanh ngọc #1F5A43 chỉ cho nút chính (chữ trắng),
    nút phụ trắng viền mảnh, nút đỏ cho "Xóa API key", ô nhập và ô chọn bo góc (viền xanh khi đang gõ), ô tích xanh ngọc,
    tab dạng nút chọn (lựa chọn đang bật nổi trắng trên rãnh nền lụa, `SegmentButton` + `Tag="on"`), tiêu đề Georgia.
  - Mỗi màn một nút chính: "Sao chép & thu gọn" và "Lưu kết nối AI" thành nút phụ ("Lưu cài đặt" vẫn lưu cả kết nối).
  - Popup: nhãn nhỏ viết hoa ("TIN ĐẾN → TIẾNG VIỆT"), Nghĩa trong ô nền lụa, cảnh báo số màu vàng nâu; độ đục khi chuột
    ở ngoài 196 → 230 để chữ phụ vẫn đạt 4,5:1 trên app chat nền đen.
  - Thanh tiêu đề màu giấy, chữ mực (`WindowLook.cs`, Windows 11) cho cửa sổ chính, Cài đặt, Xin quyền dùng.
  - 19 cặp chữ/nền đều đạt AA (4,5:1). Ảnh `tools/preview` trước/sau: 18 ảnh, hiển thị đúng.
- **Đã kiểm:**
  - `tests/core`: 78/78 (cài đặt, câu lệnh, khuôn trả lời, streaming, key của chủ app, quyền dùng với máy chủ giả).
  - `--self-check` trên Windows của GitHub: 19/19 (OCR chỉ cảnh báo); đường link máy chủ quyền dùng có trong EXE (`accessConfigured`).
  - Ảnh màn hình `tools/preview` (popup Nghĩa/Hoàn tác, Cài đặt, ba màn xin quyền): hiển thị đúng.
- **Chưa kiểm:** dịch thật bằng key OpenAI; Zalo/WhatsApp thật; luồng duyệt thật với máy chủ của chủ app.
- `tests/ctx` (hỏng từ 1.9.x) đã thay bằng `tests/core`.

# MSTrans 1.11 — Checkpoint 02/11/2026

## Trạng thái

- **Bản 1.11.0 đã đóng gói, chưa cài, chưa commit:** `dist/MSTrans-1.11.0-win-x64.zip` (+ `.sha256`), `SELF-CHECK` 14/14 trên EXE đóng gói. Ghi chú cho người dùng: [DOC-TRUOC-1.11.0.md](DOC-TRUOC-1.11.0.md). Gồm cả 1.10.4. Máy vẫn chạy 1.10.3.
- 1.11.0, theo nhật ký 26/10–02/11 (197 lần dịch nhanh, 184 yêu cầu AI đều là `translate`):
  - **Đã gỡ** (mỗi mục 0 lần dùng, hoặc hỏng):
    - F3 Smart Translate; F4 dịch hội thoại (`ConversationWindow`, `ChatRegionWindow`, phần UIA/CapturePixels của `VisibleConversationCapture`); viết lại / gợi ý trả lời.
    - Kiểm tra nghĩa (giữ `MeaningCheck.cs`, vì đó là bộ kiểm số trên máy); nhớ theo người (`Contact*`); dịch trước (`Pretranslator*`).
    - Gateway; Telegram/Messenger; chế độ tiết kiệm; chế độ clipboard; `OptimizationOptions` cùng 17 công tắc (các công tắc đang bật nay luôn bật); `ChatContextCapture` (UIA2 lúc bấm dịch).
  - **`AppSettings`** chỉ còn các mục đang dùng; file cũ vẫn nạp được, khoá lạ bị bỏ qua.
  - **Cài đặt** viết lại thành hai thẻ: "Dịch" và "Kết nối AI". **Khay** còn 5 mục.
  - **Nhóm 1–5 từ bản mobile** nằm ở `TranslationRules.cs`:
    - Phần chung và `TradeTerms` (~80 thuật ngữ, công tắc `TradeTermsEnabled`) đứng đầu câu lệnh, để cache được.
    - Luật theo ngôn ngữ đích (`For`): đổi 万/亿 ↔ nghìn/triệu/tỷ; văn phong zh/en/ja/ko; Hán Việt; xưng hô.
    - `MeaningCheck.Numbers` hiểu 万/萬/亿/億/千, số sát chữ Hán, bỏ số chú thích trong ngoặc.
  - **Ngữ cảnh:**
    - `CaptureExclusion` (`WDA_EXCLUDEFROMCAPTURE`) áp cho `PassiveWindow` (popup, chip). `ChatWindows.IsRegionUnobscured` và `ChatScreen.OwnWindowOver` bỏ qua các cửa sổ này, nên Zalo luôn được chụp từ màn hình.
    - `ScreenRefreshBudget` 1,5 → 2,5 s; WhatsApp có mức riêng 0,9 s. Lượt ép đọc WhatsApp bằng UIA3 kể cả khi tắt đọc ngầm.
    - Thêm log `context.background.miss`.
  - **Đã kiểm:**
    - `tools/draftprobe`: 12 ca phím; `exclude` (1500/1500 → 0/1500); `screen <ảnh>` trên ảnh Zalo thật (khung 396,133 1250x972; OCR 1,9 s); `settings <file>` nạp đúng `settings.json` thật.
    - `tools/preview`: ảnh Cài đặt, popup, cửa sổ chính.
  - **API thật** (`draftprobe api <settings.json>`, key người dùng, đã được đồng ý 02/11):
    - 8/8 câu mẫu đạt: @mention đầu/giữa câu, 2,5 triệu → 250万, 1.2亿 → 120 triệu, 5万 → 50 nghìn tệ, 40斤 → 40 cân (20 kg), Hán Việt, 正关/浦寨, viết tắt, chứng từ.
    - Đầu vào 2.622–2.793 token; 5/8 lần `cached` = 2.529–2.658 (chỉ trượt ở lần đầu và lần đầu khi đổi ngôn ngữ đích); mỗi câu 1,4–3,9 s.
  - **Chưa kiểm:** Zalo/WhatsApp thật.
  - **Còn mã chết vô hại:** khối UIA2 trong `ConversationContextTracker` (`EnsureContainer`… `ReadTitle`); hàm UIA trong `ChatContextAdapter`; `SelectionTranslateService` chế độ dò UIA; nhánh Selection/Draft của `QuickInsertService`.
- Nguồn từ 84 file / 15.329 dòng (1.10.3) còn 75 file / 13.150 dòng.

## 1.10.4 (gộp vào 1.11.0)

- **Bản 1.10.4 đã đóng gói, chưa cài, chưa commit:** `dist/MSTrans-1.10.4-win-x64.zip` (+ `.sha256`), `SELF-CHECK` 12/12 trên EXE đóng gói. Ghi chú: [DOC-TRUOC-1.10.4.md](DOC-TRUOC-1.10.4.md). Máy vẫn chạy 1.10.3.
- 1.10.4: phím Soạn tin (F2) không có vùng chọn thì đọc cả ô soạn bằng Ctrl+A, Ctrl+C (`DraftKeys.CopyDraftAsync`, nguồn `ChatTextOrigin.DraftCopy`, công tắc `DraftTranslateEnabled`). "Thay vào ô chat" cho nguồn này chỉ thay phần trước/sau khối @mention (`MentionText.PlanFor` + `DraftKeys.ReplaceAsync`: chọn bằng Shift+mũi tên từ hai đầu ô, chép lại để đối chiếu trước Ctrl+V, đọc lại cả ô sau khi thay). Prompt có luật chép nguyên @mention. WhatsApp: `ReadSelection` trả `Text ""` khi không chọn gì, `ComposerFocused` (UIA3) bỏ qua bước chờ Ctrl+C.
- Đã kiểm: `tools/draftprobe` (Edge `--app`, hồ sơ tạm, `mock.html` có @mention `contenteditable=false`) 12/12 ca đạt; `uiaprobe wa3 tree` xác nhận ô soạn WhatsApp nằm trong `aid=main`. **Chưa thử trên Zalo/WhatsApp thật.**
- Lý do (log 26/10–02/11): 144 lần dịch tin đi đều qua bôi đen + F2, 0 lần "Thay vào ô chat", F3 trên Zalo hết giờ 6/6; người dùng dán đè bằng Ctrl+V nên tag thành chữ thường. OpenAI cached=0 trên 184 lần dịch.
- So sánh bản iPhone/Android và đề xuất cho Windows: [docs/research/04-mobile-vs-windows.md](docs/research/04-mobile-vs-windows.md).

## Trước đó (1.10.3)

- **Bản 1.10.3 đang chạy trên máy** (cài đặt thật, từ 26/10 19:44): `dist/MSTrans-1.10.3-win-x64.zip`, commit 546b01c, `SELF-CHECK` 11/11. Ghi chú: [DOC-TRUOC-1.10.3.md](DOC-TRUOC-1.10.3.md).
- 1.10.3: Zalo đọc ngữ cảnh từ màn hình (chụp + dò khung theo màu + OCR Tesseract `vie+eng+chi_sim` trên ảnh chữ đen/trắng), không còn hỏi cây UIA của Zalo trong nền hay khi bấm dịch (`ChatScreen.cs`, `ConversationContextTracker.TickScreen`, công tắc `ZaloScreenContextEnabled`). Đọc ngầm Zalo/WhatsApp chỉ khi người dùng rảnh tay 1 s. Bấm dịch: tin đã có trong bộ nhớ thì dùng ngay; đọc ngầm tắt vẫn có ngữ cảnh Zalo bằng một lần OCR (~0,8 s).
- Lý do: log thật 19–23/10, đọc UIA chiếm Zalo ~2 giờ trên ~4 giờ dùng, chỉ 23 % lần dịch có ngữ cảnh; người dùng đã tắt đọc ngầm từ 24/10 vì lag.
- Còn hỏi UIA Zalo: F3 (đọc bản nháp) và "Thay vào ô chat", chỉ khi bấm. Nhớ theo người/dịch trước chưa có tên chat ở chế độ màn hình.

## Trước đó (1.10.2)


- **Bản 1.10.2 đã đóng gói:** `dist/MSTrans-1.10.2-win-x64.zip`, kèm file `.sha256`. EXE một file 82,8 MB, `SELF-CHECK` đạt (10/10). Commit a17a37e. Đang chạy trên máy với cài đặt thật từ 15:58.
- Ghi chú phát hành cho người dùng: [DOC-TRUOC-1.10.2.md](DOC-TRUOC-1.10.2.md) (bản trước: [DOC-TRUOC-1.10.1.md](DOC-TRUOC-1.10.1.md), [DOC-TRUOC-1.10.0.md](DOC-TRUOC-1.10.0.md)).
- Mã nguồn: git nhánh `main` trong thư mục này (mã 1.9.9 dịch ngược bằng ILSpy + XAML thật 1.9.3).

## Đã làm (theo commit)

1. **Nền:** build được trên Windows, đã sửa 4 lỗi dịch ngược.
2. **Chip Dịch** (`SelectionTranslateService.cs`, `SelectionTranslateWindow.cs`, nối ở `MainWindow.cs`):
   - Zalo và WhatsApp dùng chế độ cử chỉ chuột: kéo ≥ 6 px hoặc nhấp đúp trong vùng tin thì chip hiện; bấm chip gọi `TranslateQuickAsync(chat, read, null, anchor)`, tức đường Ctrl+C của F1.
   - App khác giữ cách dò UIA cũ, tự chuyển sang cử chỉ sau 3 lần quá thời gian.
3. **Đọc ngầm** (`ConversationContextTracker.cs`):
   - Nhớ chữ theo mã định danh UIA của từng bong bóng; đọc từ dưới lên, giới hạn 2,5 s mỗi lượt.
   - Lượt kiểm tra chỉ xem khung chứa và 2 bong bóng cuối (`TailSignature`, khoảng 80 ms).
   - Nhịp kiểm tra giãn còn 4 s khi rảnh; đọc lại toàn bộ 60 s một lần.
   - Giữ khung tin khi quay lại cùng cửa sổ; khung đang cuộn được kiểm bằng phần giao (`Visible`).
   - Bong bóng ngoài màn hình (hình chữ nhật rỗng) vẫn trúng bộ nhớ.
4. **Popup** (`QuickResultWindow.cs`): lỗi và thông báo hiện ở cỡ chữ đọc; lỗi cấu hình hiện nút "Mở cài đặt" (`MainWindow.NeedsSettings`).
5. **Cài đặt:** thẻ đồng bộ, bỏ thuật ngữ kỹ thuật, mục con phụ thuộc "Dịch nhanh". **Khay:** "Cài đặt…", đường kẻ trước "Thoát".

## 1.10.1 (commit 5cfe597)

Ba thay đổi, mỗi cái một công tắc trong `AppSettings` + `OptimizationOptions` (mục "Tối ưu & chi phí", không ở khay), mặc định bật:

1. **Ngữ cảnh WhatsApp qua UIA3** (`WhatsAppDeepReadEnabled`):
   - `WhatsAppWebReader.cs` dùng COM `CUIAutomation8` (gói NuGet `Interop.UIAutomationClient` 10.19041.0, MIT, 150 KB).
   - Đường đọc: HWND `Chrome_WidgetWin_0` → `Document` → `aid=main` → `DataItem` (dòng tin) → `TextPattern.RangeFromChild(row).GetText()`.
   - Người nói: theo vị trí bong bóng, thiếu thì theo nhãn "Bạn:"/"Tên:". Tên chat lấy từ nút rộng nhất trong `role=banner`.
   - `ConversationContextTracker.TickWhatsApp` dùng cùng chu trình với Zalo: kiểm chữ ký rẻ, chỉ đọc khi đổi, rồi `Merge` + `Pretranslator`.
   - Phần sau đọc tách thành `Publish()` và `CleanRowText()`, Zalo dùng chung.
   - Bằng chứng: `docs/research/03-uia-probe-whatsapp.md` (probe v3), `tools/uiaprobe` chế độ `wa3`/`wa2`.
2. **Khởi động dịch nhanh** (`QuickFastStartEnabled`), trong `MainWindow.TranslateQuickAsync`:
   - Gửi Ctrl+C trước, rồi hiện popup "Đang lấy nội dung…".
   - Cùng lúc gọi `AssistantClient.WarmUp` và `ConversationContextTracker.Prefetch()`.
3. **Thứ tự prompt cho caching** (`PromptCacheLayoutEnabled`), trong `AssistantClient.DirectBody`:
   - Thứ tự input: glossary, translation_memory, conversation_context, context_meta, direction, selected_message.
   - `contact_profile` chèn sau glossary. Gợi ý hồ sơ chuyển xuống cuối instructions.
   - Thêm log `ai.usage input/cached/output` (chỉ số token).

Ước lượng: phần cố định của prompt khoảng 650 token (instructions ~480 + đuôi dịch ~100 + tone/mã ngôn ngữ + schema). OpenAI chỉ cache từ 1 024 token trùng đầu. Bộ nhớ dịch và ngữ cảnh trượt mỗi tin, nên caching có thể ít khi trúng. Cần xem `ai.usage` từ log dùng thật.

Log thật 1.9.x: `quick.start` → `quick.context` trung vị 301 ms, p90 729 ms. Khoảng giữa các bước UI khác không đáng kể (trung vị 2 ms và 18 ms). Thời gian chờ OpenAI vẫn là phần lớn (trung vị 2,0 s).

## 1.10.2 (commit a17a37e)

**Lấy đoạn bôi đen trên WhatsApp không qua clipboard** (`WhatsAppSelectionEnabled`, mục "Tối ưu & chi phí", mặc định bật):

- `WhatsAppWebReader.ReadSelection(chat)`: `TextPattern.GetSelection()` của `Document` → `GetText(4001)` + `GetBoundingRectangles()`.
- `WhatsAppWebReader.Selected()` (hàm thuần, có self-check `whatsapp_selection`):
  - bỏ biểu tượng (U+FFFC) và khoảng trắng ở hai đầu;
  - trả `null` khi rỗng, khi còn U+FFFC ở giữa (ảnh/emoji mà Ctrl+C chép được thành ký tự), khi không dòng nào hiện trên màn hình, hoặc khi có dòng nằm ngoài khung `aid=main` (ví dụ danh sách chat bên trái).
- `MainWindow.CaptureTextAsync`: với app `whatsapp` (chế độ bôi đen, không phải chế độ clipboard) đọc qua UIA3 trước, trên luồng nền, chờ tối đa 500 ms; `null` hoặc quá giờ thì gửi Ctrl+C như cũ.
  - Không cần chờ nhả phím tắt như đường Ctrl+C.
  - F1, chip cử chỉ và đường dự phòng của Smart Translate đều đi qua đây. F1 khi tắt Dịch nhanh (`CaptureSelectionAndTranslateAsync`) cũng vậy.
- `TranslateQuickAsync`: khi chưa có vị trí (F1), hình chữ nhật của vùng chọn dùng làm `_quickAnchor` / `_quickSourceBounds`, nên popup đặt cạnh tin. Chip giữ vị trí cử chỉ như cũ.
- Mỗi lần đọc một dòng log `capture.whatsapp.uia result=text|none|timeout|<lỗi> chars=N ms=N`. Chỉ có độ dài, không có chữ.
- `MainWindow` dùng bản `WhatsAppWebReader` riêng, không chung với bộ đọc ngầm. Trong `ReadSelection` có `lock`, để một lần đọc quá giờ không giẫm lên lần sau.

Chạy thật (WhatsApp 2.2639 đang mở, không ở trước; dùng `wa3 sel test` và một chương trình thử gọi đúng `ReadSelection` trong `MSTrans.dll`):

| Tình huống | Kết quả |
|---|---|
| Không bôi đen | `null`; lần đầu 33–63 ms (tìm `Document` + `main`), sau đó 0–1 ms |
| Bôi đen một dòng trong tin | 3 ký tự, hình chữ nhật trong khung chat, 3 ms |
| Cả dòng tin có biểu tượng ở giữa | `null` → Ctrl+C |
| Bôi đen trong danh sách chat bên trái | `null` → Ctrl+C |
| Cửa sổ ở trước | không đổi |

Vùng chọn khi thử được tạo bằng `TextRange.Select()` qua UIA, không bằng chuột. Thử xong thu về con trỏ.

Dùng thật (log sản xuất, WhatsApp, API thật): đọc vùng bôi đen 42 ký tự trong 124 ms qua UIA3; 15 tin ngữ cảnh, tin cậy cao; OpenAI 2,1 s (chữ đầu 1,8 s); cả lần dịch 2,4 s; `ai.usage` 1 139 token vào, 0 cached, 35 ra.

## Số liệu đo trực tiếp (Zalo 26.10.11, dữ liệu thử tách riêng, không có API key)

| Chỉ số | Trước | Sau |
|---|---:|---:|
| Lượt đọc ngầm khi không có tin mới | trung vị 12 s | 0,9 s |
| Lượt kiểm tra thay đổi | 0,7 s | 0,08 s |
| CPU khi rảnh trong Zalo | 14 % một nhân | 2 % một nhân |
| `uia.selection.timeout` | hơn 4 000 lần trong log | 0 |

## Chưa làm / chưa kiểm

- Đã dịch thật 1 lần với 1.10.2 trên WhatsApp (tin gửi đi). Chưa dịch thật trên Zalo với 1.10.x; chưa bấm chip đến lúc ra bản dịch; chưa xem tận mắt popup hiện sớm; chưa đo `ai.usage` thật.
- WhatsApp: đã có ngữ cảnh (1.10.1) và lấy vùng bôi đen (1.10.2) bằng UIA3. Chưa đo CPU của WhatsApp khi bật accessibility.
- 1.10.2: chưa bôi đen bằng chuột rồi bấm F1/chip trong app thật (cần API key và đưa WhatsApp lên trước). Chưa biết emoji trong tin hiện ra là U+FFFC hay ký tự thật qua UIA (chat thử không có emoji). Nếu là U+FFFC, tin có emoji sẽ đi đường Ctrl+C.
- `tests/ctx` chưa cập nhật cho mã 1.9.9; chưa có test tự động cho chip cử chỉ và bộ nhớ theo bong bóng (đã kiểm bằng chạy thật).
- Độ trễ còn lại nằm ở OpenAI (chữ đầu tiên trung vị 1,4 s). Hướng còn lại cần chủ app quyết vì tốn phí: `service_tier: "priority"` của OpenAI; hoặc đổi model (luật hiện giữ `gpt-6-luna`).
- EXE chưa ký số.

## Cách build lại

```powershell
cd D:\Download\MSrans-1.9.9\MSTrans-1.10
dotnet publish src/MSTrans.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none --configfile NuGet.Config -o dist/MSTrans-1.10.2-win-x64
```

Xem trước giao diện không cần API: `tools/preview` (xuất PNG popup và Cài đặt).

## Công cụ trong `tools/`

- `assemble_src.py`, `bundle_extract.py`, `extract_ocrpack.py`: dựng nguồn từ EXE và tách gói OCR.
- `uiaprobe/`: dò cây UIA Zalo/WhatsApp, chỉ đọc. Không tham số: Zalo. `wa3` / `wa3 tree` / `wa3 rows`: WhatsApp qua UIA3. `wa3 sel`: vùng đang bôi đen (độ dài, hình dạng dòng, hình chữ nhật; không in chữ). `wa3 sel test`: chỉ chạy khi WhatsApp không ở trước; tự chọn dòng tin cuối qua UIA, đọc lại, rồi thu về con trỏ. `wa2`: so với UIA2.
- `preview/`: ảnh xem trước giao diện.
- `live-tracker.ps1`, `live-chip.ps1`: chạy thật (đưa app chat lên trước, dữ liệu thử tách riêng). `live-tracker.ps1 -App WhatsApp.Root` cho WhatsApp; xong trả lại cửa sổ trước đó.
