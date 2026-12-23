import { RotateCw } from 'lucide-react-native';
import { useEffect, useRef, type ReactNode } from 'react';
import { Animated, StyleSheet, View } from 'react-native';

import { gutter, radius, rowHeight, space } from '@/theme/tokens';
import { useTheme } from '@/theme/useTheme';

import { Button } from './controls';
import { Text } from './Text';
import { TileArt } from './TileArt';

/** Dòng giữ chỗ lúc đang tải, cùng kích thước với dòng bài hát thật để danh sách không nhảy. */
export function SkeletonRows({ count = 6 }: { count?: number }) {
  const theme = useTheme();
  const pulse = useRef(new Animated.Value(0.5)).current;
  useEffect(() => {
    const loop = Animated.loop(
      Animated.sequence([
        Animated.timing(pulse, { toValue: 1, duration: 700, useNativeDriver: true }),
        Animated.timing(pulse, { toValue: 0.5, duration: 700, useNativeDriver: true }),
      ]),
    );
    loop.start();
    return () => loop.stop();
  }, [pulse]);
  return (
    <Animated.View style={{ opacity: pulse }} accessibilityLabel="Đang tải" accessibilityRole="progressbar">
      {Array.from({ length: count }, (_, i) => (
        <View key={i} style={styles.skeletonRow}>
          <View style={[styles.skeletonArt, { backgroundColor: theme.surfaceHi }]} />
          <View style={{ flex: 1, gap: 8 }}>
            <View style={[styles.bar, { width: `${62 - (i % 3) * 12}%`, backgroundColor: theme.surfaceHi }]} />
            <View style={[styles.bar, { width: `${38 + (i % 2) * 10}%`, height: 10, backgroundColor: theme.surface }]} />
          </View>
        </View>
      ))}
    </Animated.View>
  );
}

export function ErrorBlock({ message, onRetry }: { message: string; onRetry: () => void }) {
  return (
    <View style={styles.block}>
      <Text variant="body" tone="textSoft" center>
        {message}
      </Text>
      <Button label="Thử lại" kind="quiet" icon={RotateCw} onPress={onRetry} />
    </View>
  );
}

type EmptyProps = { seed: string; title: string; body: string; children?: ReactNode };

/** Màn trống dạy cách dùng: một dải gạch, một câu nói rõ chuyện gì, và việc làm tiếp theo. */
export function EmptyState({ seed, title, body, children }: EmptyProps) {
  return (
    <View style={styles.empty}>
      <TileArt seed={seed} size={216} tiles={3} rows={1} corner={radius.art} />
      <Text variant="title" center style={{ marginTop: space.xl }}>
        {title}
      </Text>
      <Text variant="body" tone="textSoft" center style={{ marginTop: space.sm, maxWidth: 320 }}>
        {body}
      </Text>
      {children ? <View style={styles.emptyActions}>{children}</View> : null}
    </View>
  );
}

const styles = StyleSheet.create({
  skeletonRow: { height: rowHeight, flexDirection: 'row', alignItems: 'center', gap: space.md, paddingHorizontal: gutter },
  skeletonArt: { width: 48, height: 48, borderRadius: radius.art },
  bar: { height: 13, borderRadius: 4 },
  block: { alignItems: 'center', gap: space.lg, paddingHorizontal: gutter + 12, paddingVertical: space.xxxl },
  empty: { alignItems: 'center', paddingHorizontal: gutter + 8, paddingTop: space.xxxl, paddingBottom: space.xxl },
  emptyActions: { marginTop: space.xl, gap: space.md, alignSelf: 'stretch', maxWidth: 340, width: '100%' },
});
