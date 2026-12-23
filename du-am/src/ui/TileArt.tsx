import { memo } from 'react';
import { View, type StyleProp, type ViewStyle } from 'react-native';
import Svg, { Circle, G, Line, Path, Polygon, Rect } from 'react-native-svg';

import { radius } from '@/theme/tokens';
import { hashSeed } from '@/utils/format';

import { designTile } from './pattern';

type Props = {
  seed: string | number;
  size: number;
  /** Số viên mỗi chiều. 1 cho ảnh nhỏ trong danh sách, 2–4 cho bìa lớn. */
  tiles?: number;
  /** Số hàng khi muốn một dải gạch chữ nhật. Mặc định bằng `tiles`. */
  rows?: number;
  corner?: number;
  style?: StyleProp<ViewStyle>;
};

const GROUT = 'rgba(16, 23, 24, 0.32)';

function TileArtBase({ seed, size, tiles = 1, rows, corner = radius.art, style }: Props) {
  const design = designTile(typeof seed === 'number' ? seed : hashSeed(seed));
  const cols = tiles;
  const rowCount = rows ?? tiles;
  const height = (size / cols) * rowCount;
  const cells: { x: number; y: number }[] = [];
  for (let r = 0; r < rowCount; r++) for (let c = 0; c < cols; c++) cells.push({ x: c * 100, y: r * 100 });

  return (
    <View
      style={[{ width: size, height, borderRadius: corner, overflow: 'hidden', backgroundColor: design.ground }, style]}
      accessible={false}
      importantForAccessibility="no-hide-descendants">
      <Svg width={size} height={height} viewBox={`0 0 ${cols * 100} ${rowCount * 100}`}>
        <Rect x={0} y={0} width={cols * 100} height={rowCount * 100} fill={design.ground} />
        {cells.map((cell) => (
          <G key={`${cell.x}-${cell.y}`} transform={`translate(${cell.x} ${cell.y})`}>
            {design.shapes.map((s, i) =>
              s.kind === 'circle' ? (
                <Circle key={i} cx={s.cx} cy={s.cy} r={s.r} fill={s.fill} />
              ) : s.kind === 'path' ? (
                <Path key={i} d={s.d} fill={s.fill} />
              ) : (
                <Polygon key={i} points={s.points} fill={s.fill} />
              ),
            )}
          </G>
        ))}
        {Array.from({ length: cols - 1 }, (_, i) => (
          <Line key={`v${i}`} x1={(i + 1) * 100} y1={0} x2={(i + 1) * 100} y2={rowCount * 100} stroke={GROUT} strokeWidth={1.6} />
        ))}
        {Array.from({ length: rowCount - 1 }, (_, i) => (
          <Line key={`h${i}`} x1={0} y1={(i + 1) * 100} x2={cols * 100} y2={(i + 1) * 100} stroke={GROUT} strokeWidth={1.6} />
        ))}
      </Svg>
    </View>
  );
}

export const TileArt = memo(TileArtBase);
