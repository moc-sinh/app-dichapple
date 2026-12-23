import { palettes, pigments, type Palette } from '@/theme/tokens';
import { designTile, MOTIF_COUNT, TILE_SCHEMES } from '@/ui/pattern';
import { hashSeed } from '@/utils/format';

function luminance(hex: string): number {
  const n = parseInt(hex.slice(1), 16);
  const channel = (v: number) => {
    const c = v / 255;
    return c <= 0.03928 ? c / 12.92 : ((c + 0.055) / 1.055) ** 2.4;
  };
  return 0.2126 * channel((n >> 16) & 255) + 0.7152 * channel((n >> 8) & 255) + 0.0722 * channel(n & 255);
}

function contrast(a: string, b: string): number {
  const [hi, lo] = [luminance(a), luminance(b)].sort((x, y) => y - x);
  return (hi + 0.05) / (lo + 0.05);
}

describe.each(Object.entries(palettes) as [string, Palette][])('bảng màu %s', (_name, p) => {
  // [chữ, nền] cho mọi cặp chữ trên nền mà giao diện thật sự dùng.
  const textPairs: [keyof Palette, keyof Palette][] = [
    ['text', 'bg'],
    ['text', 'surface'],
    ['text', 'surfaceHi'],
    ['textSoft', 'bg'],
    ['textSoft', 'surface'],
    ['textFaint', 'bg'],
    ['textFaint', 'surface'],
    ['tint', 'bg'],
    ['tint', 'surface'],
    ['onTint', 'tint'],
    ['savedText', 'bg'],
    ['savedText', 'surface'],
    ['onSaved', 'saved'],
    ['danger', 'bg'],
    ['danger', 'surface'],
  ];

  it.each(textPairs)('%s trên %s đạt tương phản 4,5:1', (fg, bg) => {
    expect(contrast(p[fg], p[bg])).toBeGreaterThanOrEqual(4.5);
  });

  it('dấu "đã lưu" và màu nhấn tách khỏi nền ít nhất 3:1', () => {
    expect(contrast(p.saved, p.bg)).toBeGreaterThanOrEqual(3);
    expect(contrast(p.saved, p.surface)).toBeGreaterThanOrEqual(3);
    expect(contrast(p.tint, p.bg)).toBeGreaterThanOrEqual(3);
  });
});

describe('designTile', () => {
  it('cùng hạt giống cho cùng viên gạch', () => {
    const seed = hashSeed('audius:D7KyD');
    expect(designTile(seed)).toEqual(designTile(seed));
  });

  it('dùng hết mọi mẫu và mọi phối màu', () => {
    const motifs = new Set<number>();
    const schemes = new Set<number>();
    for (let i = 0; i < 400; i++) {
      const d = designTile(hashSeed(`bài-${i}`));
      motifs.add(d.motif);
      schemes.add(d.scheme);
    }
    expect(motifs.size).toBe(MOTIF_COUNT);
    expect(schemes.size).toBe(TILE_SCHEMES.length);
  });

  it('chỉ vẽ bằng bột màu của bảng gạch, trong khung 100×100', () => {
    const allowed = new Set<string>(Object.values(pigments));
    for (let seed = 0; seed < TILE_SCHEMES.length * MOTIF_COUNT; seed++) {
      const d = designTile(seed);
      expect(allowed.has(d.ground)).toBe(true);
      expect(d.shapes.length).toBeGreaterThan(0);
      for (const shape of d.shapes) {
        expect(allowed.has(shape.fill)).toBe(true);
        if (shape.kind === 'circle') {
          expect(shape.r).toBeGreaterThan(0);
          expect(shape.cx).toBeGreaterThanOrEqual(0);
          expect(shape.cx).toBeLessThanOrEqual(100);
        }
      }
    }
  });

  it('nhận cả số âm và số lớn mà không lỗi', () => {
    expect(() => designTile(-1)).not.toThrow();
    expect(() => designTile(2 ** 32 + 7)).not.toThrow();
    expect(designTile(-1).shapes.length).toBeGreaterThan(0);
  });
});
