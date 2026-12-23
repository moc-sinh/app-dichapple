import { useRouter } from 'expo-router';
import { Pause, Play, RotateCw, SkipForward } from 'lucide-react-native';
import { ActivityIndicator, Pressable, StyleSheet, View } from 'react-native';

import { usePlayer } from '@/state/player';
import { gutter, hit, space } from '@/theme/tokens';
import { useTheme } from '@/theme/useTheme';

import { Artwork } from './Artwork';
import { Text } from './Text';

export const MINI_PLAYER_HEIGHT = 62;

/** Thanh "đang phát" nằm ngay trên thanh tab. Chạm để mở trình phát đầy đủ. */
export function MiniPlayer() {
  const theme = useTheme();
  const router = useRouter();
  const track = usePlayer((s) => s.current);
  const status = usePlayer((s) => s.status);
  const error = usePlayer((s) => s.error);
  const progress = usePlayer((s) => (s.duration > 0 ? Math.min(1, s.position / s.duration) : 0));
  const hasNext = usePlayer((s) => s.queue.length > 1);
  if (!track) return null;

  const Icon = status === 'error' ? RotateCw : status === 'playing' || status === 'loading' ? Pause : Play;
  const toggleLabel = status === 'error' ? 'Phát lại' : status === 'playing' || status === 'loading' ? 'Tạm dừng' : 'Phát';

  return (
    <View style={[styles.wrap, { backgroundColor: theme.surface, borderTopColor: theme.hairline }]}>
      <View style={[styles.progressTrack, { backgroundColor: theme.hairline }]}>
        <View style={[styles.progressFill, { backgroundColor: theme.tint, width: `${progress * 100}%` }]} />
      </View>
      <Pressable
        accessibilityRole="button"
        accessibilityLabel={`Đang phát: ${track.title}, ${track.artist}`}
        accessibilityHint="Mở trình phát"
        testID="mini-player"
        onPress={() => router.push('/player')}
        style={({ pressed }) => [styles.main, { opacity: pressed ? 0.7 : 1 }]}>
        <Artwork uri={track.artworkSmall} seed={track.key} size={42} />
        <View style={{ flex: 1, gap: 1 }}>
          <Text variant="label" numberOfLines={1}>
            {track.title}
          </Text>
          <Text variant="caption" tone={error ? 'danger' : 'textSoft'} numberOfLines={1}>
            {error ?? track.artist}
          </Text>
        </View>
      </Pressable>
      <Pressable
        accessibilityRole="button"
        accessibilityLabel={toggleLabel}
        hitSlop={hit}
        onPress={() => usePlayer.getState().toggle()}
        style={({ pressed }) => [styles.button, { opacity: pressed ? 0.55 : 1 }]}>
        {status === 'loading' ? (
          <ActivityIndicator size="small" color={theme.text} />
        ) : (
          <Icon size={24} color={theme.text} fill={Icon === RotateCw ? 'none' : theme.text} strokeWidth={Icon === RotateCw ? 2 : 0} />
        )}
      </Pressable>
      {hasNext ? (
        <Pressable
          accessibilityRole="button"
          accessibilityLabel="Bài kế tiếp"
          hitSlop={hit}
          onPress={() => usePlayer.getState().next()}
          style={({ pressed }) => [styles.button, { opacity: pressed ? 0.55 : 1 }]}>
          <SkipForward size={22} color={theme.text} fill={theme.text} strokeWidth={2} />
        </Pressable>
      ) : null}
    </View>
  );
}

const styles = StyleSheet.create({
  wrap: {
    height: MINI_PLAYER_HEIGHT,
    flexDirection: 'row',
    alignItems: 'center',
    borderTopWidth: StyleSheet.hairlineWidth,
    paddingRight: gutter - 10,
  },
  progressTrack: { position: 'absolute', left: 0, right: 0, top: 0, height: 2 },
  progressFill: { height: 2 },
  main: { flex: 1, height: '100%', flexDirection: 'row', alignItems: 'center', gap: space.md, paddingLeft: gutter },
  button: { width: 44, height: 44, alignItems: 'center', justifyContent: 'center' },
});
