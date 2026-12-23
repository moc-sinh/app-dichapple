/**
 * Bảng màu lấy từ gạch bông: bột màu pha xi măng, lì và hơi phấn, không bóng.
 * Mỗi màu có một việc: cổ vịt = chạm được / đang chọn, vàng đất = đã nằm trong máy,
 * đỏ gạch = lỗi và xoá. Nền không phải xám trung tính mà là than pha cổ vịt.
 */
export type Scheme = 'light' | 'dark';

export type Palette = {
  bg: string;
  surface: string;
  surfaceHi: string;
  hairline: string;
  text: string;
  textSoft: string;
  textFaint: string;
  tint: string;
  onTint: string;
  tintWash: string;
  saved: string;
  savedText: string;
  onSaved: string;
  danger: string;
  scrim: string;
};

export const palettes: Record<Scheme, Palette> = {
  dark: {
    bg: '#101718',
    surface: '#182122',
    surfaceHi: '#212C2D',
    hairline: '#2B3839',
    text: '#EEE8DA',
    textSoft: '#A3B0AB',
    textFaint: '#7F8D89',
    tint: '#63C2B4',
    onTint: '#08201E',
    tintWash: '#16302E',
    saved: '#E0A83E',
    savedText: '#E0A83E',
    onSaved: '#2A1C00',
    danger: '#E8826D',
    scrim: 'rgba(5, 10, 10, 0.62)',
  },
  light: {
    bg: '#F3F1E9',
    surface: '#FBFAF5',
    surfaceHi: '#E9E6DB',
    hairline: '#D8D4C6',
    text: '#162021',
    textSoft: '#4F5C59',
    textFaint: '#626E6B',
    tint: '#0F6660',
    onTint: '#F3F1E9',
    tintWash: '#DCEBE6',
    // Vàng đất đậm hơn bản tối để viên gạch "đã lưu" tách khỏi nền sáng ít nhất 3:1.
    saved: '#B57F1C',
    savedText: '#7E5606',
    onSaved: '#2A1C00',
    danger: '#A8402B',
    scrim: 'rgba(22, 32, 33, 0.42)',
  },
};

/** Bột màu dùng để vẽ gạch (bìa thay thế, biểu tượng, màn trống). */
export const pigments = {
  than: '#222B2D',
  coVit: '#1F6F6B',
  coVitNhat: '#7FB7AE',
  vangDat: '#D8A548',
  doGach: '#B5503C',
  nga: '#EFE9DC',
  xanhLo: '#7E9AAE',
  hongDat: '#D9A79A',
} as const;

export const space = { xs: 4, sm: 8, md: 12, lg: 16, xl: 20, xxl: 28, xxxl: 40 } as const;
export const radius = { art: 6, control: 12, sheet: 22, pill: 999 } as const;
/** Lề hai bên của mọi màn hình. */
export const gutter = 20;
/** Chiều cao một dòng bài hát: bìa 48 + đệm, đủ vùng chạm 48dp. */
export const rowHeight = 64;
export const hit = { top: 10, bottom: 10, left: 10, right: 10 } as const;

export const displayFont = 'JosefinSans_700Bold';
