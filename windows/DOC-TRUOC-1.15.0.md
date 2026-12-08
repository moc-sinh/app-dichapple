# MSTrans Windows 1.15.0 — Hội thoại nghe thẳng tiếng máy tính (cuộc gọi, video) (08/12/2026)

Nối tiếp 1.14.0, cùng nhánh `claude/desktop-hoithoai` (nguồn: `D:/Claude/worktrees/mstrans-desktop-hoithoai`).
Bản Mac không đổi (vẫn 1.3.0).

## Mới

- **Ô "Nguồn nghe" trên màn Hội thoại**, cạnh Tiếng đối tác và Cách dịch:
  - **Micrô** (như cũ): nghe người ngồi quanh máy.
  - **Máy tính**: nghe thẳng tiếng Windows đang phát, tức là tiếng bên kia của cuộc gọi Zalo, Zoom, Teams, hay tiếng
    một video. Không cần mở loa to cho micrô thu lại; **đeo tai nghe vẫn dịch được**.
  Chọn khi chưa bấm Nghe; đang nghe thì ô này khoá, như Cách dịch. Lựa chọn được nhớ cho lần sau.
- **Lượt của bạn vẫn là nút Tôi nói.** Khi nghe tiếng máy tính, micrô được mở sẵn bên cạnh; giữ Tôi nói (hoặc phím
  Space) thì máy chuyển sang nghe micrô, kèm 0,3 giây ngay trước lúc bấm để không mất chữ đầu, thả ra thì nghe lại
  cuộc gọi. Máy không có micrô: vẫn nghe và dịch được bên kia, bấm Tôi nói thì báo rõ là thiếu micrô.
- **Tiếng của chính MSTrans được bỏ ra khỏi tiếng máy tính** (Windows 10 bản 2004 trở lên, Windows 11). Nhờ vậy ở nguồn
  Máy tính:
  - Bên kia nói chen lúc máy đang đọc bản dịch vẫn được nghe, không mất chữ (cả ba cách dịch).
  - Dịch liền bật Đọc to: giọng dịch phát song song ngay khi bên kia nói, không phải chờ họ ngừng.
  - Soniox bật Đọc to: đọc ngay, không chờ khoảng lặng.
  Đây là chỗ bản Windows trước giờ kém điện thoại nhất (mục 1 của `DOC-TRUOC-1.14.0.md`), nay hết với cuộc gọi. Nghe
  phòng bằng micrô thì vẫn như cũ (chưa khử tiếng vọng).
- Windows đời cũ không bỏ riêng được tiếng MSTrans: app tự lấy cả hỗn hợp loa, và cư xử như micrô (tạm không nghe lúc
  máy đọc). Đổi loa/tai nghe giữa chừng: app tự chuyển theo thiết bị Windows đang dùng.
- Khi máy tính không phát gì, Windows không gửi âm thanh nào. App tự chèn khoảng lặng theo đồng hồ, nên câu vẫn kết
  thúc đúng lúc và phiên Soniox / Dịch liền không bị treo.
- Chữ trên màn đổi theo nguồn: "Đang nghe máy tính", "Nghe máy tính đang tắt"; mục Bắt đầu hội thoại có thêm dòng
  hướng dẫn Nguồn nghe.

## Cách dùng cho một cuộc gọi

1. Mở cuộc gọi (Zalo, Zoom…), nên đeo tai nghe.
2. MSTrans › Hội thoại › Nguồn nghe: **Máy tính**. Chọn Tiếng đối tác và Cách dịch như thường.
3. Bấm **Nghe**: lời bên kia hiện bằng tiếng Việt.
4. Muốn dịch lời mình: giữ **Tôi nói** trong lúc nói. Bản dịch hiện trên màn (và được đọc qua loa/tai nghe của bạn).

## Giới hạn cần biết

- **Bên kia cuộc gọi không tự nghe được giọng dịch của MSTrans.** Giọng dịch phát ra loa/tai nghe của bạn; muốn nó đi
  vào cuộc gọi cần một "micrô ảo" (thiết bị âm thanh ảo), chưa làm. Dùng loa ngoài thì micrô cuộc gọi có thể thu lại
  được, nhưng chất lượng tuỳ ứng dụng gọi. Thực tế: đọc bản dịch trên màn, hoặc dán chữ vào khung chat.
- Bật Đọc to mà dùng loa ngoài: giọng tiếng Việt có thể lọt vào micrô của cuộc gọi. Nên đeo tai nghe.
- Chưa có chế độ "nghe cả hai cùng lúc" (micrô + máy tính trộn làm một). Lý do: mở loa thì tiếng cuộc gọi bị nghe hai
  lần; đeo tai nghe thì lời của bạn bị tính là lời "bên kia". Cách đúng là hai kênh riêng (máy tính = bên kia,
  micrô = bạn, không cần giữ nút): việc lớn hơn, để sau.
- Trong lúc bạn giữ Tôi nói, lời bên kia nói chen không được nghe (một dòng âm thanh tại một lúc).
- Nhạc hay video đang phát cũng là "tiếng máy tính": app sẽ nghe và dịch cả chúng.
- Một số thiết bị (USB, Bluetooth, HDMI) khi tắt tiếng hoặc vặn nhỏ hẳn thì Windows cũng làm nhỏ tiếng thu được.
  Đừng tắt tiếng; muốn im thì đeo tai nghe.
- Khi nghe tiếng máy tính, Windows hiện biểu tượng micrô đang dùng: đó là micrô mở sẵn cho nút Tôi nói.

## Đã kiểm chứng bằng máy (08/12/2026, Windows 11 bản 26300)

- **Thu tiếng thật trên máy này.** Một chương trình khác phát tiếng tút 7300 Hz ở −60 dB (không nghe thấy), chương
  trình thu phát thêm tiếng tút 8900 Hz của chính nó:
  - cách mới (bỏ tiếng của mình): mở trong 13–20 ms; tiếng chương trình khác **nghe được** (cao hơn nền 32 dB), tiếng
    của chính mình **không lọt** (bằng nền). Đo 2 lần.
  - cách dự phòng (cả hỗn hợp loa): cả hai tiếng đều nghe được, đúng như dự tính.
  - âm thu về đủ theo đồng hồ (3,97–4,02 giây âm cho 4 giây), và là tiếng thật đang phát trên máy (giọng nói, đỉnh
    chưa vỡ).
  Chạy lại: `tests/audio -- --tone 7300 14 -60` ở một cửa sổ, `tests/audio -- --hear-computer 4 [--whole]` ở cửa sổ khác.
- Lõi 248/248, kết nối 17/17, cuộc họp 8/8 (2 bài mới: nguồn Máy tính với Chính xác và với Dịch liền), âm thanh đạt
  (thêm 7 dòng: đồng hồ khoảng lặng, mở/đóng tiếng máy tính, một phiên có lượt Tôi nói). App tự kiểm 25/25, bản 1.15.0,
  0 lỗi, 0 cảnh báo.
- Đã thử làm hỏng: gỡ từng chỗ sửa trong model (không tắt nghe lúc máy đọc; không lấy 0,3 giây cuối của cuộc gọi làm
  lời mình; vẫn gửi tiếng cuộc gọi lúc máy nói lời mình) thì bài thử tương ứng báo hỏng.
- Ảnh màn hình (`tools/preview`): `conversation-3-computer-sound`, `conversation-4-computer-sound-empty`; cửa sổ hẹp
  470 px ba ô chọn vẫn thẳng hàng.

## Chưa kiểm

- **Chưa dịch một cuộc gọi thật từ đầu đến cuối** (cần key và một cuộc gọi của chủ app): mới kiểm phần thu âm thật và
  phần model bằng dịch vụ giả.
- Chưa thử trên Windows 10, chưa thử máy không có loa/micrô thật (đường báo lỗi chỉ qua bài thử), chưa thử đổi tai
  nghe giữa chừng ở cách dự phòng.
- Chưa đo lúc máy hoàn toàn không phát gì (lúc thử máy đang phát tiếng): phần chèn khoảng lặng chỉ qua bài thử đồng hồ.

## Còn lại từ 1.14.0

Mục 2–7 của `DOC-TRUOC-1.14.0.md` (chọn micrô/loa bản Mac, canh đường truyền chết lặng, cắm micrô khác giữa chừng, cỡ
chữ và gộp câu trên màn Hội thoại, giọng mặc định) chưa đổi. Mục 1 (khử tiếng vọng Windows) nay chỉ còn cho nguồn
Micrô. Bản Mac chưa có nguồn Máy tính.
