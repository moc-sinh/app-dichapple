import { useRef, useState } from 'react';
import { PanResponder, StyleSheet, View } from 'react-native';

import { useTheme } from '@/theme/useTheme';
import { formatDuration } from '@/utils/format';

import { Text } from './Text';

type Props = { position: number; duration: number; onSeek: (seconds: number) => void };

/** Thanh tua. Chạm hoặc kéo ở bất kỳ đâu trên thanh; chỉ tua thật khi thả tay để không giật tiếng. */
export function Scrubber({ position, duration, onSeek }: Props) {
  const theme = useTheme();
  const width = useRef(1);
  const start = useRef(0);
  const [drag, setDrag] = useState<number | null>(null);
  const latest = useRef({ duration, onSeek });
  latest.current = { duration, onSeek };

  const responder = useRef(
    PanResponder.create({
      onStartShouldSetPanResponder: () => true,
      onMoveShouldSetPanResponder: () => true,
      onPanResponderTerminationRequest: () => false,
      onPanResponderGrant: (e) => {
        // Các lớp con không nhận chạm, nên locationX luôn tính từ mép trái của thanh.
        start.current = clamp(e.nativeEvent.locationX / width.current);
        setDrag(start.current);
      },
      onPanResponderMove: (_e, g) => setDrag(clamp(start.current + g.dx / width.current)),
      onPanResponderRelease: (_e, g) => {
        const value = clamp(start.current + g.dx / width.current);
        setDrag(null);
        if (latest.current.duration > 0) latest.current.onSeek(value * latest.current.duration);
      },
      onPanResponderTerminate: () => setDrag(null),
    }),
  ).current;

  const live = duration > 0 ? Math.min(1, position / duration) : 0;
  const fraction = drag ?? live;
  const shown = drag != null ? drag * duration : position;

  return (
    <View>
      <View
        {...responder.panHandlers}
        onLayout={(e) => {
          width.current = Math.max(1, e.nativeEvent.layout.width);
        }}
        accessible
        accessibilityRole="adjustable"
        accessibilityLabel="Vị trí phát"
        accessibilityValue={{ min: 0, max: Math.round(duration), now: Math.round(shown), text: formatDuration(shown) }}
        accessibilityActions={[{ name: 'increment' }, { name: 'decrement' }]}
        onAccessibilityAction={(e) => onSeek(position + (e.nativeEvent.actionName === 'increment' ? 10 : -10))}
        style={styles.touch}>
        <View pointerEvents="none" style={[styles.track, { backgroundColor: theme.hairline }]}>
          <View style={[styles.fill, { backgroundColor: theme.tint, width: `${fraction * 100}%` }]} />
        </View>
        <View
          pointerEvents="none"
          style={[
            styles.thumb,
            { backgroundColor: theme.tint, left: `${fraction * 100}%`, transform: [{ scale: drag != null ? 1.35 : 1 }] },
          ]}
        />
      </View>
      <View style={styles.times}>
        <Text variant="caption" tone="textSoft" tabular>
          {formatDuration(shown)}
        </Text>
        <Text variant="caption" tone="textSoft" tabular>
          {formatDuration(duration > 0 ? duration : null)}
        </Text>
      </View>
    </View>
  );
}

function clamp(n: number): number {
  return Math.max(0, Math.min(1, n));
}

const styles = StyleSheet.create({
  touch: { height: 40, justifyContent: 'center' },
  track: { height: 4, borderRadius: 2, overflow: 'hidden' },
  fill: { height: 4 },
  thumb: { position: 'absolute', width: 14, height: 14, borderRadius: 7, marginLeft: -7 },
  times: { flexDirection: 'row', justifyContent: 'space-between', marginTop: 2 },
});
