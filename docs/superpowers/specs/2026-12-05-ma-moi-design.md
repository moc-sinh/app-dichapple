# Mã mời: mở khoá MSTrans không cần Gmail (05/12/2026)

## Vì sao

Cách xin quyền hiện nay: người dùng gõ tên + Gmail, chờ email mã 6 số, gõ mã, rồi chờ chủ app duyệt.
Với người chủ app đã quen (nhân viên kho, người nhà), bước Gmail thừa và vụng: phải mở hộp thư,
chép mã, rồi vẫn chờ. Minh muốn một cách "tinh tế hơn việc nhập Gmail" và đã chọn **mã mời**:
chủ app tạo mã trong Sheet, gửi qua Zalo, người nhận dán vào app là dùng được ngay.

## Mục tiêu

- Người được mời mở khoá trong một bước: dán mã → **Mở khoá** → dùng được, có luôn key chủ app cấp.
- Chủ app tạo mã trong 2 cú bấm, ngay trong Sheet MSTrans, kèm sẵn tin nhắn để gửi Zalo.
- Chủ app vẫn thu hồi / cấp lại từng máy như bây giờ (Sheet Thiết bị, link trong email).
- Cả 4 app: iPhone, Android, Windows, Mac.

## Không làm

- Không bỏ cách xin bằng email: vẫn còn, ẩn sau một link nhỏ.
- Không có tài khoản, mật khẩu, đăng nhập Google trong app.
- Không đổi cách kiểm tra quyền định kỳ (`status`), số ngày chạy không mạng, hay bàn phím iPhone.

## Điều làm hỏng việc dù "chạy được"

- Người lạ đoán được mã, hoặc gọi được việc tạo mã mà không phải chủ app.
- Máy chủ cũ (chưa dán mã mới) làm app báo lỗi khó hiểu hoặc khoá cứng người dùng.
- Giao diện thêm rối: phải là một ô, một nút chính.

## Minh đã quyết

- Dùng mã mời (05/12/2026). Mỗi mã có tên người được mời và số máy được dùng (mặc định 1).
- Mã dạng **MS-7K3P-Q9XD**, không có chữ dễ nhầm (0/O, 1/I).
- Màn đầu tiên: **Mở khoá MSTrans**, một ô **Mã mời**, một nút **Mở khoá**; link nhỏ
  **Chưa có mã? Xin quyền bằng email** giữ cách cũ.
- Mã đúng là mở ngay, không chờ duyệt. Mã sai / hết hạn / dùng đủ máy thì báo rõ, vd
  "Mã này đã dùng đủ 1 máy. Nhờ chủ app tạo mã mới."
- Sau khi build, chủ app dán mã máy chủ mới vào Apps Script và triển khai **Phiên bản mới** (giữ link).

## Cách làm

### Máy chủ (`server/MSTransAccess.gs`)

**Sheet mới "Mã mời"** (tạo khi cần, như hai sheet kia). Cột:
Tên · Mã mời · Số máy · Đã dùng · Hết hạn · Ngày tạo · Tin nhắn gửi.
Mã để chữ thường thấy (chủ app cần chép); Sheet vốn chỉ chủ app mở được và đã chứa key, nên không
băm. Xoá dòng là huỷ mã; sửa ô Hết hạn hay Số máy là gia hạn / thêm máy.

**Menu trong Sheet:** `onOpen` thêm menu **MSTrans › Tạo mã mời…**. Hộp thoại nhỏ (HtmlService, màu
Quiet Luxury): ô Tên người được mời, ô Số máy (1–20, mặc định 1), nút **Tạo mã**. Tạo xong hộp thoại
hiện mã to, tin nhắn soạn sẵn và nút **Chép tin nhắn**. Tin nhắn:

> Chào Lan, đây là mã mở khoá MSTrans của bạn: MS-7K3P-Q9XD
> Mở app MSTrans, dán mã vào ô Mã mời rồi bấm Mở khoá. Mã dùng được đến 12/12/2026.

**Tạo mã** (`createInvite(name, devices)`): 8 ký tự ngẫu nhiên từ 32 ký tự
`23456789ABCDEFGHJKLMNPQRSTUVWXYZ` (32^8 ≈ 1,1 nghìn tỉ khả năng), lấy từ UUID ngẫu nhiên của
Google, không trùng mã đang có. Hết hạn sau 7 ngày.
*Chặn người lạ:* hàm này gọi được từ trang (google.script.run), mà trang duyệt của web app mở cho
mọi người. Nên nó chỉ chạy khi người đang dùng (`Session.getActiveUser`) chính là chủ script
(`getEffectiveUser`), và không rỗng. Khách mở web app thì người đang dùng là rỗng → từ chối.
Hàm mở hộp thoại gọi `SpreadsheetApp.getUi()` trước tiên, ngoài Sheet sẽ lỗi ngay.

**Việc mới cho app: `redeem`** `{action, device, secret, code, platform, app}`
1. Kiểm `device`, `secret` như các việc khác. Chuẩn hoá mã: viết hoa, bỏ mọi thứ không phải chữ/số,
   bỏ "MS" ở đầu nếu còn 10 ký tự. Không đủ 8 ký tự trong bảng chữ → `bad_code`.
2. Giới hạn đoán: 10 lần/giờ mỗi máy, 300 lần sai/ngày toàn máy chủ → `too_many_codes`.
3. Trong khoá (LockService): tìm dòng mã trong "Mã mời". Không có → `unknown_code` (tính một lần sai).
   Quá hạn → `invite_expired`.
4. Máy này đã có dòng trong Thiết bị:
   - secret khác → `not_yours` (như cũ);
   - đã **Đã duyệt** và ghi chú là chính mã này → trả lời như `status`, **không** tính thêm máy
     (bấm Mở khoá lần hai, cài lại cùng dữ liệu).
5. Đã dùng ≥ Số máy → `invite_used_up` kèm `devices` (để app nói "đã dùng đủ 1 máy").
6. Ghi máy vào Thiết bị: Tên = tên trong mã mời, Email để trống, Trạng thái **Đã duyệt**, Ngày xin và
   Ngày duyệt = bây giờ, Máy, Phiên bản app, Ghi chú "Mã mời MS-7K3P-Q9XD", token link duyệt mới.
   Máy đã từng xin bằng email, bị từ chối hay thu hồi mà có mã mời mới: được duyệt lại (chủ app đã
   chủ động mời). Cộng 1 vào Đã dùng.
7. Gửi chủ app email ngắn: "Lan vừa mở khoá MSTrans trên Windows" + nút **Thu hồi** (link trang duyệt
   như cũ). Hết hạn mức email thì bỏ qua, không chặn việc mở khoá.
8. Trả lời như `status` (`reply_`): `approved`, tên, `leaseDays`, key.

Từ đây máy đó là một máy bình thường: kiểm tra định kỳ, thu hồi, cấp lại đều như cũ.

**Máy chủ cũ** (chưa dán bản mới) trả `bad_request` cho `redeem`. App hiểu là "máy chủ chưa nhận mã
mời" và nói: "Máy chủ của chủ app chưa nhận mã mời. Nhờ chủ app cập nhật, hoặc bấm Xin quyền bằng
email." Không xoá gì trên máy.

### Bốn app

Lõi (`Shared/Access.swift`, `Access.kt`, `AccessService.cs`) thêm:
- `inviteCode(text)`: chuẩn hoá như máy chủ, trả `MS-XXXX-XXXX` hoặc rỗng/nil. Dán cả câu tin nhắn
  Zalo vào ô cũng được: tìm cụm `MS-xxxx-xxxx` trong chữ trước.
- `redeem(code, platform, app)` gửi `redeem`; câu trả lời đi qua đúng đường của `status`
  (lưu trạng thái, hạn, key). Thành công thì nhớ tên.
- Lời báo mới:

| Mã lỗi | Lời báo |
|---|---|
| `bad_code` | Mã mời có dạng MS-7K3P-Q9XD. Kiểm tra lại. |
| `unknown_code` | Mã mời không đúng, hoặc chủ app đã huỷ. Kiểm tra lại từng chữ. |
| `invite_expired` | Mã mời đã quá hạn. Nhờ chủ app tạo mã mới. |
| `invite_used_up` | Mã này đã dùng đủ N máy. Nhờ chủ app tạo mã mới. |
| `too_many_codes` | Nhập sai mã quá nhiều lần. Thử lại sau một giờ. |
| `bad_request` khi `redeem` | Máy chủ của chủ app chưa nhận mã mời. Nhờ chủ app cập nhật, hoặc bấm Xin quyền bằng email. |

Màn xin quyền: khi chưa xin bao giờ (trạng thái none, hoặc bị máy chủ quên), màn đầu là
**Mở khoá MSTrans**:
- Tiêu đề serif "Mở khoá MSTrans", một câu: "Dán mã mời chủ app gửi cho bạn."
- Ô **Mã mời** (chữ đơn cách, tự viết hoa), nút chính **Mở khoá** (tắt khi ô trống).
- Lỗi hiện trong hộp đỏ nhạt như hiện nay.
- Dưới cùng, link nhỏ màu nhạt **Chưa có mã? Xin quyền bằng email** → màn cũ (tên + Gmail);
  màn cũ có link ngược **Đã có mã mời?**.
- Các màn Chờ duyệt / Từ chối / Thu hồi: thêm link nhỏ **Có mã mời mới?** dẫn về màn Mở khoá
  (người bị thu hồi được chủ app mời lại).

Khi app đã mở khoá: như bây giờ.

Bàn phím iPhone / lời khoá: "Mở app MSTrans để mở khoá bằng mã mời, rồi quay lại đây."

### Hướng dẫn

`docs/HUONG-DAN-CAP-QUYEN.md`: phần mới "Mời người dùng bằng mã" (tạo mã, gửi Zalo, huỷ, gia hạn),
và phần "Cập nhật máy chủ" (dán mã mới › Triển khai › Quản lý các bản triển khai › sửa › Phiên bản
mới; giữ nguyên link). Hướng dẫn cài các app: dòng "Có mã mời thì dán vào ô Mã mời".

## Bài thử

- Máy chủ (Node, giả lập Google): tạo mã (bảng chữ, không trùng, chặn người lạ), mở khoá đúng, chuẩn hoá
  (chữ thường, thiếu gạch, dán cả câu), sai, quá hạn, dùng đủ máy, cùng máy bấm lại không tính thêm,
  xoá dòng = huỷ, máy bị thu hồi được mời lại, `not_yours`, giới hạn đoán, email báo chủ app, menu.
- iPhone/Mac (Tests/Access), Android (AccessTest), Windows (tests/core): chuẩn hoá mã, thân yêu cầu
  `redeem`, nhận key khi thành công, từng lời báo, máy chủ cũ.
- Ảnh màn Mở khoá: Windows (preview trên máy), Mac (CI), iPhone/Android theo CI hiện có.

## Mình tự quyết (Minh xem lại được)

- Mã hết hạn sau **7 ngày** kể từ lúc tạo (sửa ô Hết hạn để gia hạn).
- Mã nằm chữ thường trong Sheet, không băm (chủ app cần chép lại; Sheet đã chứa key).
- Người dùng mã mời không có email trong Sheet; Ghi chú ghi mã đã dùng.
- Máy bị thu hồi mà nhập mã mời mới thì được mở lại.
- Giới hạn đoán: 10 lần/giờ mỗi máy, 300 lần sai/ngày toàn máy chủ.
- Không phiên bản mới cho các app (các bản 1.x đang thử chưa phát hành).
