import Svg, { Path, Polygon, Rect } from 'react-native-svg';

import { useTheme } from '@/theme/useTheme';

export type SaveState = 'none' | 'queued' | 'running' | 'saved' | 'error';

type Props = { state: SaveState; fraction?: number | null; bytes?: number; size?: number };

/**
 * Dấu hiệu riêng của ứng dụng: lưu một bài là "lát một viên gạch".
 * Ô trống có mũi tên = tải được; bốn góc vàng đất lần lượt đầy lên = đang tải;
 * viên gạch vàng đất nguyên vẹn = đã nằm trong máy.
 */
export function SaveMark({ state, fraction, bytes = 0, size = 24 }: Props) {
  const theme = useTheme();
  const stroke = state === 'error' ? theme.danger : state === 'none' ? theme.tint : theme.saved;

  if (state === 'saved') {
    return (
      <Svg width={size} height={size} viewBox="0 0 24 24">
        <Rect x={2} y={2} width={20} height={20} rx={4.5} fill={theme.saved} />
        <Polygon points="12,5.5 18.5,12 12,18.5 5.5,12" fill={theme.onSaved} opacity={0.9} />
        <Polygon points="12,9.2 14.8,12 12,14.8 9.2,12" fill={theme.saved} />
      </Svg>
    );
  }

  // Máy chủ không báo dung lượng thì ước lượng theo số byte đã nhận, tiến dần tới đầy.
  const progress = state === 'running' ? (fraction ?? 1 - Math.exp(-bytes / 6_000_000)) : 0;
  const quad = (i: number) => Math.max(0, Math.min(1, progress * 4 - i));
  const cells: [number, number][] = [
    [3.5, 3.5],
    [12.5, 3.5],
    [12.5, 12.5],
    [3.5, 12.5],
  ];

  return (
    <Svg width={size} height={size} viewBox="0 0 24 24">
      {state === 'running' &&
        cells.map(([x, y], i) => <Rect key={i} x={x} y={y} width={8} height={8} rx={1.5} fill={theme.saved} opacity={quad(i)} />)}
      <Rect
        x={2.75}
        y={2.75}
        width={18.5}
        height={18.5}
        rx={4.5}
        fill="none"
        stroke={stroke}
        strokeWidth={1.5}
        strokeDasharray={state === 'queued' ? '3 2.6' : undefined}
      />
      {state === 'none' && (
        <Path d="M12 7v8.4M8.4 12.2 12 15.8l3.6-3.6" stroke={stroke} strokeWidth={1.7} strokeLinecap="round" strokeLinejoin="round" fill="none" />
      )}
      {state === 'error' && (
        <Path d="M12 7.2v5.6M12 16.2v.4" stroke={stroke} strokeWidth={1.9} strokeLinecap="round" fill="none" />
      )}
    </Svg>
  );
}
