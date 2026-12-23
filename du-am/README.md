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

## Ảnh màn hình

Chụp từ bản xem thử trên trình duyệt ở khổ điện thoại (390×844), dữ liệu thật từ Audius và Internet Archive.

![Chế độ tối: Khám phá, Tìm kiếm, Trình phát, Album, Thư viện](docs/screenshots/tong-quan-toi.jpg)

![Chế độ sáng: Khám phá, Trình phát, Album, Thư viện, Thư viện trống](docs/screenshots/tong-quan-sang.jpg)

Ảnh từng màn nằm trong `docs/screenshots/`.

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

## Tự build APK Android

Cần JDK 17 trở lên và Android SDK (biến `ANDROID_HOME` trỏ tới SDK).

```bash
npx expo prebuild --platform android
```

```bash
cd android && ./gradlew assembleRelease -PreactNativeArchitectures=arm64-v8a
```

Tệp ra ở `android/app/build/outputs/apk/release/app-release.apk`. Bản này ký bằng khoá thử nghiệm của Android, cài tay lên máy mình được nhưng không đưa lên Google Play được; muốn phát hành cần tạo khoá ký riêng. Bỏ tham số `-PreactNativeArchitectures` nếu cần cả bản cho máy ảo x86.

## Build cho iPhone

Chưa biên dịch được, vì cần máy Mac có Xcode và tài khoản Apple Developer. Đã kiểm tra được trên Linux: lệnh dưới đây sinh ra dự án Xcode `DuAm.xcodeproj` với tên hiển thị "Dư Âm", mã gói `com.mocsinh.duam`, đã bật phát âm thanh nền và không xin quyền micro.

```bash
npx expo prebuild --platform ios
```

Lệnh này trên máy Mac sẽ cài luôn CocoaPods và tạo `ios/DuAm.xcworkspace`. Mở tệp đó bằng Xcode, chọn Team ký ứng dụng rồi chạy lên máy. Cách khác không cần Mac là dịch vụ EAS Build của Expo.

## Đã kiểm chứng gì, chưa kiểm chứng gì

Đã chạy và qua (trên máy Linux, 23/12/2026):

- `npm run typecheck`: không lỗi.
- `npm test`: 91 kiểm thử qua, gồm đọc dữ liệu Audius và Internet Archive, lọc bài tải được, hàng đợi tải, thư viện, trình phát (chuyển bài, lặp, lỗi, hết giờ chờ), độ tương phản màu.
- Đóng gói JavaScript cho web, Android và iOS bằng Metro.
- Chạy thử tự động trên trình duyệt ở khổ điện thoại, cả chế độ sáng và tối, với dữ liệu thật: mở ứng dụng, phát một bài thịnh hành, mở trình phát, tạm dừng, tìm "piano", bật bộ lọc tải được, mở album, lưu hai bài, phát bài đã lưu, xem Thư viện, mở Cài đặt.

- Build bản phát hành Android bằng Gradle: ra tệp APK cho máy arm64 (hầu hết điện thoại Android hiện nay), Android 7.0 trở lên, đã kèm sẵn mã JavaScript. Kiểm tra bằng `aapt2` và `apksigner`: tên gói `com.mocsinh.duam`, nhãn "Dư Âm", chữ ký hợp lệ. Tệp APK này **chưa được cài và chạy trên máy nào**.

Chưa kiểm chứng được, vì máy dựng không có điện thoại, máy ảo hay Xcode:

- Chạy trên điện thoại Android thật và iPhone thật.
- Tải tệp về bộ nhớ máy trên thiết bị (trên trình duyệt chỉ thử được bản giữ trong bộ nhớ tab).
- Phát nền khi tắt màn hình, điều khiển từ màn hình khoá và tai nghe.
- Thêm tệp nhạc bằng trình chọn tệp của máy.
- Build iOS (cần máy Mac).

## Lưu ý về quyền dùng nhạc

- **Audius**: điều khoản API cho phép phát trực tuyến. Việc lưu về máy dựa trên việc nghệ sĩ tự bật tải cho bài và API công khai điểm tải đó; điều khoản API không nói rõ việc ứng dụng bên ngoài giữ thư viện ngoại tuyến. Nếu định phát hành rộng, nên hỏi Audius.
- **Internet Archive**: quyền dùng đến từ giấy phép Creative Commons của từng album, không phải từ Archive. Ứng dụng hiện giấy phép và dẫn về trang gốc; giấy phép có chữ NC nghĩa là không dùng để kinh doanh.
- Ứng dụng tự giới thiệu với Internet Archive bằng tên `DuAm/1.0` theo yêu cầu của họ đối với phần mềm tự động.

## Cấu trúc

```
src/app/        các màn hình (expo-router): (tabs)/index, search, library; player; album/[id]; settings
src/music/      nguồn nhạc: Audius, Internet Archive, giấy phép
src/state/      trình phát, hàng đợi tải, thư viện, tệp
src/ui/         thành phần giao diện, gạch bông (pattern.ts, TileArt, SaveMark)
src/theme/      màu, khoảng cách, phông
tests/          kiểm thử tự động
docs/           ảnh màn hình
PRODUCT.md      mô tả sản phẩm
DESIGN.md       hệ thống thiết kế
```

## Giả định của người viết

- Tên "Dư Âm", mã gói `com.mocsinh.duam`.
- Dùng Expo thay vì viết riêng Kotlin và Swift.
- Phong cách gạch bông, màu cổ vịt và vàng đất.
- Bỏ SoundCloud, dùng Audius và Internet Archive (lý do ở trên).
