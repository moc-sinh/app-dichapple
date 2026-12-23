---
name: Dư Âm
description: Ứng dụng nghe và lưu nhạc, lát bằng gạch bông
colors:
  dark-bg: "#101718"
  dark-surface: "#182122"
  dark-surface-hi: "#212C2D"
  dark-hairline: "#2B3839"
  dark-text: "#EEE8DA"
  dark-text-soft: "#A3B0AB"
  dark-text-faint: "#7F8D89"
  dark-tint: "#63C2B4"
  dark-on-tint: "#08201E"
  dark-saved: "#E0A83E"
  dark-danger: "#E8826D"
  light-bg: "#F3F1E9"
  light-surface: "#FBFAF5"
  light-surface-hi: "#E9E6DB"
  light-hairline: "#D8D4C6"
  light-text: "#162021"
  light-text-soft: "#4F5C59"
  light-text-faint: "#626E6B"
  light-tint: "#0F6660"
  light-on-tint: "#F3F1E9"
  light-saved: "#B57F1C"
  light-saved-text: "#7E5606"
  light-danger: "#A8402B"
  on-saved: "#2A1C00"
  pigment-than: "#222B2D"
  pigment-co-vit: "#1F6F6B"
  pigment-co-vit-nhat: "#7FB7AE"
  pigment-vang-dat: "#D8A548"
  pigment-do-gach: "#B5503C"
  pigment-nga: "#EFE9DC"
  pigment-xanh-lo: "#7E9AAE"
  pigment-hong-dat: "#D9A79A"
typography:
  display:
    fontFamily: "Josefin Sans"
    fontSize: "34px"
    fontWeight: 700
    lineHeight: "42px"
    letterSpacing: "-0.4px"
  wordmark:
    fontFamily: "Josefin Sans"
    fontSize: "30px"
    fontWeight: 700
    lineHeight: "38px"
    letterSpacing: "0.2px"
  title:
    fontFamily: "system-ui"
    fontSize: "20px"
    fontWeight: 700
    lineHeight: "26px"
    letterSpacing: "-0.2px"
  headline:
    fontFamily: "system-ui"
    fontSize: "16px"
    fontWeight: 600
    lineHeight: "22px"
  body:
    fontFamily: "system-ui"
    fontSize: "16px"
    fontWeight: 400
    lineHeight: "23px"
  label:
    fontFamily: "system-ui"
    fontSize: "15px"
    fontWeight: 600
    lineHeight: "20px"
  sub:
    fontFamily: "system-ui"
    fontSize: "14px"
    fontWeight: 400
    lineHeight: "19px"
  caption:
    fontFamily: "system-ui"
    fontSize: "12.5px"
    fontWeight: 500
    lineHeight: "16px"
rounded:
  art: "6px"
  control: "12px"
  sheet: "22px"
spacing:
  xs: "4px"
  sm: "8px"
  md: "12px"
  lg: "16px"
  xl: "20px"
  xxl: "28px"
  xxxl: "40px"
  gutter: "20px"
components:
  button-primary:
    backgroundColor: "{colors.dark-tint}"
    textColor: "{colors.dark-on-tint}"
    typography: "{typography.label}"
    rounded: "{rounded.control}"
    height: "48px"
    padding: "0 20px"
  button-quiet:
    backgroundColor: "{colors.dark-surface-hi}"
    textColor: "{colors.dark-text}"
    typography: "{typography.label}"
    rounded: "{rounded.control}"
    height: "48px"
    padding: "0 20px"
  chip:
    backgroundColor: "{colors.dark-surface}"
    textColor: "{colors.dark-text}"
    typography: "{typography.label}"
    height: "40px"
    padding: "0 16px"
  chip-selected:
    backgroundColor: "{colors.dark-tint}"
    textColor: "{colors.dark-on-tint}"
  track-row:
    height: "64px"
    padding: "8px 20px"
  save-mark-saved:
    backgroundColor: "{colors.dark-saved}"
    textColor: "{colors.on-saved}"
    size: "24px"
  mini-player:
    backgroundColor: "{colors.dark-surface}"
    height: "62px"
---

# Dư Âm

## Overview

Thế giới hình ảnh của Dư Âm là **gạch bông**: loại gạch xi măng in hoa văn lát nền nhà Việt, màu bột lì, hơi phấn, mỗi viên đối xứng bốn phía để khi ghép lại thành hoa lớn hơn.

Ý tưởng chủ đạo là **"lát gạch"**: lưu một bài hát về máy là lát một viên gạch vào nền nhà mình. Một bài tải được hiện ô vuông trống có mũi tên; đang tải thì bốn góc vàng đất lần lượt đầy lên; lưu xong là một viên gạch vàng nguyên vẹn. Người dùng chỉ cần học một dấu hiệu này là hiểu cả ứng dụng.

Đây là ứng dụng để làm việc (tìm, nghe, lưu), nên hoa văn không trang trí khắp nơi. Gạch chỉ xuất hiện ở bốn chỗ: bìa thay thế khi bài không có bìa, màn trống, nền mờ của trình phát, và biểu tượng ứng dụng. Mọi chỗ còn lại là mặt phẳng yên tĩnh để bìa nhạc và tên bài nổi lên.

Ảnh tham chiếu nằm trong `docs/screenshots/`.

Phong cách này do người viết chọn trong một phiên làm việc không có chủ dự án duyệt; đổi được.

## Colors

Nền không phải xám trung tính mà là than pha cổ vịt. Mỗi màu nhấn có đúng một việc và không dùng lẫn:

| Vai trò | Tối | Sáng | Nghĩa |
| --- | --- | --- | --- |
| `tint` (cổ vịt) | `#63C2B4` | `#0F6660` | Chạm được, đang chọn, đang phát |
| `saved` (vàng đất) | `#E0A83E` | `#B57F1C` | Đã nằm trong máy, đang tải về máy |
| `danger` (đỏ gạch) | `#E8826D` | `#A8402B` | Lỗi và xoá |

- Vàng đất không bao giờ dùng để trang trí hay làm nút. Thấy vàng nghĩa là "trong máy".
- Chữ vàng trên nền sáng dùng `savedText` `#7E5606`, vì `saved` không đủ tương phản cho chữ.
- Bìa nhạc không bao giờ bị phủ màu hay làm mờ.
- Bột màu (`pigment-*`) chỉ để vẽ gạch, không dùng cho giao diện.
- Mọi cặp chữ trên nền đạt 4,5:1; dấu hiệu không phải chữ đạt 3:1. `tests/design.test.ts` kiểm tra điều này.

Ứng dụng theo chế độ sáng/tối của máy; không có công tắc riêng.

## Typography

- **Josefin Sans 700** chỉ cho tiếng nói của chính ứng dụng ở cỡ lớn: chữ "Dư Âm" và tên màn hình (Tìm kiếm, Thư viện, Cài đặt). Nét hình học của nó hợp với hoa văn gạch và hiển thị đủ dấu tiếng Việt.
- **Chữ hệ thống** (San Francisco trên iOS, Roboto trên Android) cho mọi thứ còn lại. Tên bài và tên nghệ sĩ có thể thuộc bất kỳ ngôn ngữ nào, nên phải dùng phông có đủ ký tự.
- Thời lượng, dung lượng, số thứ tự dùng chữ số đều cột (`tabular-nums`) để không nhảy khi đổi giá trị.
- Chữ co giãn theo cỡ chữ hệ thống, tối đa 1,5 lần (tiêu đề lớn 1,25 lần).
- Không viết hoa toàn bộ, trừ nhãn nhóm ngắn trong Cài đặt.

## Layout

- Một lề ngang duy nhất `20px` cho mọi màn.
- Hàng bài hát cao tối thiểu `64px` với các cột cố định: bìa `48px` (hoặc số thứ tự trong album), tên và nghệ sĩ co giãn, dấu lưu `48px` ở mép phải. Bài không tải được thì cột dấu lưu để trống, không hiện nút mờ.
- Vùng chạm tối thiểu `44px`; nút biểu tượng có thêm vùng đệm.
- Thanh mini (62px) luôn nằm ngay trên thanh tab và trên mọi màn có danh sách, kể cả màn album.
- Trình phát đầy đủ trượt lên từ dưới; kéo hoặc bấm mũi tên để đóng.
- Kệ ngang (album, nghe tiếp) để lộ một phần thẻ kế tiếp để báo là cuộn được.
- Chỉ hỗ trợ điện thoại cầm dọc.

## Elevation & Depth

Gần như phẳng. Thứ bậc đến từ ba mức nền (`bg`, `surface`, `surfaceHi`) và đường kẻ mảnh `hairline`, không dùng bóng đổ cho thẻ. Hai ngoại lệ: bìa lớn trong trình phát có bóng mềm để tách khỏi nền gạch, và bảng lựa chọn từ dưới lên có lớp phủ tối phía sau.

## Shapes

- Bìa và gạch: bo `6px`, gần vuông như viên gạch thật.
- Nút, ô tìm kiếm, thẻ nhóm: bo `12px`.
- Bảng trượt từ dưới: bo `22px` ở hai góc trên.
- Nút phát chính trong trình phát là hình tròn duy nhất của ứng dụng.
- Hoa văn gạch vẽ trong ô 100×100 từ sáu mẫu (hoa bốn cánh, sao tám cánh, vòng góc, quả trám, bán nguyệt, chong chóng) và mười phối màu. Mỗi bài có một viên riêng, suy ra từ mã bài, nên luôn cố định.

## Components

- **SaveMark** (`src/ui/SaveMark.tsx`): dấu hiệu riêng của ứng dụng, năm trạng thái: tải được (viền cổ vịt, mũi tên), chờ (viền vàng nét đứt), đang tải (bốn ô vàng đầy dần), đã lưu (viên gạch vàng), lỗi (viền đỏ, chấm than). Dùng y nguyên ở hàng bài, trình phát, nút "Lưu cả album" và bộ lọc tìm kiếm.
- **TrackRow**: chạm để phát, giữ để mở bảng lựa chọn (lưu, xoá, mở trang gốc). Bài đang phát đổi tên sang màu cổ vịt và có biểu tượng sóng âm.
- **TileArt / Artwork**: bìa thật khi có; trong lúc bìa đang tải hoặc lỗi thì hiện viên gạch của bài đó.
- **Button**: chính (nền cổ vịt), phụ (nền `surfaceHi`), nguy hiểm (chữ đỏ gạch). Mỗi màn tối đa một nút chính.
- **Chip**: lọc thể loại và bộ lọc tìm kiếm; chọn thì đổ nền cổ vịt.
- **MiniPlayer**, **Scrubber**, **Sheet**, **EmptyState** (dải ba viên gạch, một câu giải thích, hành động kế tiếp), **SkeletonRows**, **ErrorBlock** (nói rõ chuyện gì xảy ra và có nút thử lại).

## Do's and Don'ts

Nên:

- Giữ vàng đất chỉ cho nghĩa "trong máy".
- Nói thật về việc tải: bài nào tải được hiện dấu, bài nào không thì trình phát ghi rõ "Nghệ sĩ chưa bật tải cho bài này".
- Luôn ghi nguồn và giấy phép của bài, dẫn về trang gốc.
- Viết tiếng Việt thường ngày: "Lưu về máy", "Trong máy", "Nghe tiếp".

Không nên:

- Rải hoa văn gạch làm nền cho danh sách hay thẻ.
- Dùng tên, màu cam hay biểu tượng của SoundCloud hoặc bất kỳ dịch vụ nào khác.
- Phủ màu, làm mờ hay cắt tròn bìa nhạc.
- Thêm màu nhấn thứ tư.
- Hiện nút tải bị vô hiệu hoá; bài không tải được thì không có nút.
