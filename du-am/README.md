# Dư Âm

Ứng dụng nghe nhạc và lưu nhạc về máy cho Android và iOS, giao diện tiếng Việt, một bộ mã nguồn (Expo / React Native).

> Bản này được dựng trong một phiên làm việc qua đêm, không có chủ dự án duyệt từng bước. Những chỗ ghi **giả định** là lựa chọn của người viết và đổi được.

## Điều cần biết trước: chưa có SoundCloud

Yêu cầu gốc là kết nối SoundCloud để nghe và tải nhạc. Phần đó **không làm**, vì [Điều khoản sử dụng API của SoundCloud](https://developers.soundcloud.com/docs/api/terms-of-use) (bản hiệu lực 30/3/2024) cấm đúng những việc này:

- ứng dụng bên ngoài không được có chức năng lưu tệp, tải về hay cho nghe ngoại tuyến, *kể cả khi người đăng đã bật cho tải trên SoundCloud*;
- không được làm dịch vụ nghe nhạc thay thế, hay trộn nhạc SoundCloud với nguồn khác trong một trình phát;
- muốn có khoá API phải có gói Artist Pro trả phí.

Cách lách (cào `client_id` từ trang web, rip luồng phát) không được dùng trong dự án này.

Thay vào đó, ứng dụng làm đúng trải nghiệm được yêu cầu, gồm tìm, nghe, một chạm là lưu về máy và nghe khi mất mạng, trên các nguồn cho phép:

| Nguồn | Nghe trực tuyến | Lưu về máy | Cần khoá |
| --- | --- | --- | --- |
| [Audius](https://audius.co) | Mọi bài công khai | Chỉ bài nghệ sĩ bật tải, không kèm điều kiện | Không |
| [Internet Archive](https://archive.org/details/netlabels), hãng đĩa mạng có giấy phép Creative Commons | Có | Có, kèm giấy phép | Không |
| Tệp nhạc có sẵn trong máy | Có | Chép vào thư viện của ứng dụng | Không |

Jamendo đã được xét và loại, vì điều khoản API của họ cấm nghe ngoại tuyến.

## Ứng dụng có gì

- **Khám phá**: nghe tiếp bài gần đây, album tải tự do, bài thịnh hành trong tuần theo thể loại.
- **Tìm kiếm**: bài hát và album; bộ lọc "Chỉ bài tải được".
- **Trình phát**: thanh mini luôn ở dưới, trình phát đầy đủ có tua, lặp, bài trước/sau; phát nền và điều khiển từ màn hình khoá (cấu hình sẵn, xem mục kiểm chứng).
- **Thư viện**: nhạc đã lưu trong máy, hàng đợi tải có tiến độ, huỷ, thử lại; thêm tệp nhạc từ máy.
- **Cài đặt**: dung lượng đã dùng, xoá nhạc đã lưu, nguồn nhạc và điều khoản của từng nguồn.
- Chế độ sáng và tối theo máy.

Dấu hiệu "lát gạch": ô vuông có mũi tên là bài tải được; đang tải thì viên gạch lấp dần; lưu xong là viên gạch vàng.

## Chạy thử

Cần Node 22 trở lên.

```bash
npm install
```

Xem nhanh trên trình duyệt (bản xem thử: nhạc lưu chỉ giữ trong bộ nhớ của tab, tải lại trang là mất):

```bash
npm run web
```

Chạy trên điện thoại Android (cần Android Studio và máy thật hoặc máy ảo):

```bash
npm run android
```

Chạy trên iPhone (cần máy Mac có Xcode):

```bash
npm run ios
```

Kiểm tra mã nguồn:

```bash
npm run typecheck
```

```bash
npm test
```

## Cấu trúc

```
src/app/        các màn hình (expo-router): (tabs)/index, search, library; player; album/[id]; settings
src/music/      nguồn nhạc: Audius, Internet Archive, giấy phép
src/state/      trình phát, hàng đợi tải, thư viện, tệp
src/ui/         thành phần giao diện, gạch bông (pattern.ts, TileArt, SaveMark)
src/theme/      màu, khoảng cách, phông
tests/          kiểm thử tự động
```

## Giả định của người viết

- Tên "Dư Âm", mã gói `com.mocsinh.duam`.
- Dùng Expo thay vì viết riêng Kotlin và Swift.
- Phong cách gạch bông, màu cổ vịt và vàng đất.
- Bỏ SoundCloud, dùng Audius và Internet Archive (lý do ở trên).
