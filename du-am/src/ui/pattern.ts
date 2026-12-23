import { pigments } from '@/theme/tokens';

/**
 * Vẽ một viên gạch bông trong ô 100×100. Mọi mẫu đều đối xứng bốn phía, nên khi lát
 * cạnh nhau các góc và cạnh ghép lại thành bông hoa lớn hơn, đúng như gạch thật.
 */
export type Shape =
  | { kind: 'path'; d: string; fill: string }
  | { kind: 'circle'; cx: number; cy: number; r: number; fill: string }
  | { kind: 'polygon'; points: string; fill: string };

export type TileDesign = { ground: string; shapes: Shape[]; motif: number; scheme: number };

const P = pigments;
/** [nền, hình chính, hình phụ, điểm nhấn] */
export const TILE_SCHEMES: readonly (readonly [string, string, string, string])[] = [
  [P.nga, P.coVit, P.vangDat, P.than],
  [P.than, P.vangDat, P.nga, P.doGach],
  [P.coVit, P.nga, P.vangDat, P.than],
  [P.doGach, P.nga, P.than, P.vangDat],
  [P.xanhLo, P.nga, P.than, P.vangDat],
  [P.vangDat, P.than, P.nga, P.doGach],
  [P.hongDat, P.coVit, P.nga, P.than],
  [P.nga, P.doGach, P.coVit, P.vangDat],
  [P.than, P.coVitNhat, P.nga, P.vangDat],
  [P.coVitNhat, P.than, P.nga, P.doGach],
];

const CORNERS: readonly (readonly [number, number])[] = [
  [0, 0],
  [100, 0],
  [100, 100],
  [0, 100],
];

function cornerDisc(r: number, fill: string): Shape[] {
  return CORNERS.map(([x, y]) => ({ kind: 'circle', cx: x, cy: y, r, fill }));
}

function cornerTriangles(leg: number, fill: string): Shape[] {
  return CORNERS.map(([x, y]) => {
    const dx = x === 0 ? leg : -leg;
    const dy = y === 0 ? leg : -leg;
    return { kind: 'polygon', points: `${x},${y} ${x + dx},${y} ${x},${y + dy}`, fill };
  });
}

function diamond(half: number, fill: string): Shape {
  return { kind: 'polygon', points: `50,${50 - half} ${50 + half},50 50,${50 + half} ${50 - half},50`, fill };
}

const MOTIFS: readonly ((a: string, b: string, c: string, ground: string) => Shape[])[] = [
  // Hoa bốn cánh
  (a, b, c) => [
    ...CORNERS.map<Shape>(([x, y]) => ({ kind: 'path', d: `M50 50 Q50 ${y} ${x} ${y} Q${x} 50 50 50 Z`, fill: a })),
    ...cornerDisc(20, b),
    { kind: 'circle', cx: 50, cy: 50, r: 9, fill: c },
  ],
  // Sao tám cánh
  (a, b, c) => {
    const pts: string[] = [];
    for (let i = 0; i < 16; i++) {
      const r = i % 2 === 0 ? 44 : 28;
      const t = (Math.PI / 8) * i - Math.PI / 2;
      pts.push(`${(50 + r * Math.cos(t)).toFixed(2)},${(50 + r * Math.sin(t)).toFixed(2)}`);
    }
    return [
      ...cornerTriangles(22, b),
      { kind: 'polygon', points: pts.join(' '), fill: a },
      { kind: 'circle', cx: 50, cy: 50, r: 15, fill: b },
      { kind: 'circle', cx: 50, cy: 50, r: 6, fill: c },
    ];
  },
  // Vòng góc
  (a, b, c, ground) => [...cornerDisc(46, a), ...cornerDisc(33, ground), ...cornerDisc(21, b), ...cornerDisc(9, c), diamond(11, c)],
  // Quả trám
  (a, b, c) => [...cornerTriangles(20, c), diamond(44, a), diamond(25, b), { kind: 'circle', cx: 50, cy: 50, r: 7, fill: c }],
  // Bán nguyệt trên cạnh
  (a, b, c) => {
    const mids: [number, number][] = [
      [50, 0],
      [100, 50],
      [50, 100],
      [0, 50],
    ];
    return [
      ...mids.map<Shape>(([x, y]) => ({ kind: 'circle', cx: x, cy: y, r: 31, fill: a })),
      ...mids.map<Shape>(([x, y]) => ({ kind: 'circle', cx: x, cy: y, r: 16, fill: b })),
      ...cornerDisc(11, c),
      { kind: 'circle', cx: 50, cy: 50, r: 10, fill: c },
    ];
  },
  // Chong chóng
  (a, b, c) => [
    { kind: 'polygon', points: '50,50 0,0 50,0', fill: a },
    { kind: 'polygon', points: '50,50 100,0 100,50', fill: a },
    { kind: 'polygon', points: '50,50 100,100 50,100', fill: a },
    { kind: 'polygon', points: '50,50 0,100 0,50', fill: a },
    { kind: 'polygon', points: '50,50 50,0 100,0', fill: b },
    { kind: 'polygon', points: '50,50 100,50 100,100', fill: b },
    { kind: 'polygon', points: '50,50 50,100 0,100', fill: b },
    { kind: 'polygon', points: '50,50 0,50 0,0', fill: b },
    { kind: 'circle', cx: 50, cy: 50, r: 12, fill: c },
  ],
];

export const MOTIF_COUNT = MOTIFS.length;

/** Cùng một hạt giống luôn cho cùng một viên gạch. */
export function designTile(seed: number): TileDesign {
  const s = seed >>> 0;
  const scheme = s % TILE_SCHEMES.length;
  const motif = Math.floor(s / TILE_SCHEMES.length) % MOTIFS.length;
  const [ground, a, b, c] = TILE_SCHEMES[scheme];
  return { ground, shapes: MOTIFS[motif](a, b, c, ground), motif, scheme };
}
