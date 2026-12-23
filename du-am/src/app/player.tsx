import { LinearGradient } from 'expo-linear-gradient';
import * as Linking from 'expo-linking';
import { useRouter } from 'expo-router';
import { ChevronDown, ExternalLink, Pause, Play, Repeat, Repeat1, RotateCw, SkipBack, SkipForward, Trash2 } from 'lucide-react-native';
import { useState } from 'react';
import { ActivityIndicator, Pressable, StyleSheet, useWindowDimensions, View } from 'react-native';
import { useSafeAreaInsets } from 'react-native-safe-area-context';

import { SOURCE_NAMES, type Track } from '@/music/types';
import { useLibrary } from '@/state/library';
import { usePlayer } from '@/state/player';
import { pressSave, saveLabel, useSaveState } from '@/state/useSaveState';
import { radius, space } from '@/theme/tokens';
import { useTheme } from '@/theme/useTheme';
import { Artwork } from '@/ui/Artwork';
import { Button, IconButton } from '@/ui/controls';
import { SaveMark } from '@/ui/SaveMark';
import { Scrubber } from '@/ui/Scrubber';
import { Sheet } from '@/ui/Sheet';
import { Text } from '@/ui/Text';
import { TileArt } from '@/ui/TileArt';

const SIDE = 28;

function SaveControl({ track }: { track: Track }) {
  const theme = useTheme();
  const save = useSaveState(track);
  const [confirm, setConfirm] = useState(false);
  if (track.source === 'local') {
    return (
      <Text variant="sub" tone="textSoft" center>
        Tệp nằm sẵn trong máy
      </Text>
    );
  }
  if (!track.canDownload && save.state === 'none') {
    return (
      <Text variant="sub" tone="textSoft" center>
        Nghệ sĩ chưa bật tải cho bài này. Nghe trực tuyến thì vẫn được.
      </Text>
    );
  }
  const saved = save.state === 'saved';
  return (
    <>
      <Pressable
        accessibilityRole="button"
        accessibilityLabel={saved ? 'Đã lưu trong máy. Chạm để xoá khỏi máy.' : saveLabel(save)}
        onPress={() => {
          if (pressSave(track, save.state) === 'ask-remove') setConfirm(true);
        }}
        style={({ pressed }) => [
          styles.save,
          { backgroundColor: saved ? theme.surface : theme.surfaceHi, borderColor: saved ? theme.saved : 'transparent', opacity: pressed ? 0.75 : 1 },
        ]}>
        <SaveMark state={save.state} fraction={save.fraction} bytes={save.bytes} size={22} />
        <Text variant="label" tabular style={{ color: saved ? theme.savedText : theme.text }}>
          {save.state === 'error' ? (save.error ?? 'Tải lại') : saveLabel(save)}
        </Text>
      </Pressable>
      {confirm ? (
        <Sheet
          visible
          onClose={() => setConfirm(false)}
          title={track.title}
          subtitle="Bài này đang nằm trong máy và nghe được khi không có mạng."
          actions={[
            { label: 'Xoá khỏi máy', icon: Trash2, danger: true, onPress: () => useLibrary.getState().removeSaved(track.key) },
          ]}
        />
      ) : null}
    </>
  );
}

export default function PlayerScreen() {
  const theme = useTheme();
  const router = useRouter();
  const insets = useSafeAreaInsets();
  const { width, height } = useWindowDimensions();
  const track = usePlayer((s) => s.current);
  const status = usePlayer((s) => s.status);
  const error = usePlayer((s) => s.error);
  const position = usePlayer((s) => s.position);
  const duration = usePlayer((s) => s.duration);
  const repeat = usePlayer((s) => s.repeat);
  const queueLength = usePlayer((s) => s.queue.length);
  const index = usePlayer((s) => s.index);

  const close = () => (router.canGoBack() ? router.back() : router.replace('/'));

  if (!track) {
    return (
      <View style={[styles.screen, { backgroundColor: theme.bg, paddingTop: insets.top + space.md, justifyContent: 'center' }]}>
        <Text variant="title" center>
          Chưa có bài nào đang phát
        </Text>
        <Button label="Về Khám phá" onPress={close} style={{ marginTop: space.xl, alignSelf: 'center' }} />
      </View>
    );
  }

  const frame = Math.min(width, 520);
  const art = Math.round(Math.min(frame - SIDE * 2, height * 0.38, 360));
  const playing = status === 'playing' || status === 'loading';
  const MainIcon = status === 'error' ? RotateCw : playing ? Pause : Play;
  const RepeatIcon = repeat === 'one' ? Repeat1 : Repeat;
  const repeatLabel = repeat === 'off' ? 'Lặp lại: tắt' : repeat === 'all' ? 'Lặp lại: cả danh sách' : 'Lặp lại: một bài';
  const credit = [SOURCE_NAMES[track.source], track.license].filter(Boolean).join(' · ');

  return (
    <View style={[styles.screen, { backgroundColor: theme.bg }]}>
      {/* Nền gạch riêng của bài, mờ dần xuống: mỗi bài có một "sàn nhà" của nó. */}
      <View pointerEvents="none" style={[StyleSheet.absoluteFill, { alignItems: 'center' }]}>
        <View style={{ opacity: 0.2 }}>
          <TileArt seed={track.key} size={Math.max(width, 360)} tiles={4} rows={3} corner={0} />
        </View>
        <LinearGradient
          colors={[`${theme.bg}00`, theme.bg]}
          locations={[0, 0.82]}
          style={{ position: 'absolute', top: 0, left: 0, right: 0, height: Math.max(width, 360) * 0.75 }}
        />
      </View>

      <View style={[styles.frame, { width: frame, paddingTop: insets.top + space.xs, paddingBottom: insets.bottom + space.lg }]}>
        <View style={styles.top}>
          <IconButton icon={ChevronDown} label="Đóng trình phát" onPress={close} size={26} />
          <View style={{ flex: 1, alignItems: 'center' }}>
            <Text variant="caption" tone="textSoft">
              {queueLength > 1 ? `Bài ${index + 1} trên ${queueLength}` : 'Đang phát'}
            </Text>
          </View>
          {track.pageUrl ? (
            <IconButton
              icon={ExternalLink}
              label={`Mở trang gốc trên ${SOURCE_NAMES[track.source]}`}
              onPress={() => Linking.openURL(track.pageUrl!).catch(() => undefined)}
              size={20}
            />
          ) : (
            <View style={{ width: 44 }} />
          )}
        </View>

        <View style={styles.artWrap}>
          <View style={[styles.artShadow, { borderRadius: radius.art + 4 }]}>
            <Artwork uri={track.artwork ?? track.artworkSmall} seed={track.key} size={art} tiles={3} corner={radius.art + 4} />
          </View>
        </View>

        <View style={{ gap: 4 }}>
          <Text style={styles.trackTitle} numberOfLines={2} accessibilityRole="header">
            {track.title}
          </Text>
          <Text variant="body" tone="textSoft" numberOfLines={1}>
            {track.artist}
          </Text>
        </View>

        <View style={{ marginTop: space.lg }}>
          <Scrubber position={position} duration={duration} onSeek={(s) => usePlayer.getState().seekTo(s)} />
        </View>

        {error ? (
          <Text variant="sub" tone="danger" center style={{ marginTop: space.sm }}>
            {error}
          </Text>
        ) : null}

        <View style={styles.controls}>
          <IconButton
            icon={RepeatIcon}
            label={repeatLabel}
            onPress={() => usePlayer.getState().cycleRepeat()}
            color={repeat === 'off' ? theme.textFaint : theme.tint}
          />
          <IconButton icon={SkipBack} label="Bài trước" onPress={() => usePlayer.getState().previous()} size={30} />
          <Pressable
            accessibilityRole="button"
            accessibilityLabel={status === 'error' ? 'Phát lại' : playing ? 'Tạm dừng' : 'Phát'}
            onPress={() => usePlayer.getState().toggle()}
            style={({ pressed }) => [styles.play, { backgroundColor: theme.tint, transform: [{ scale: pressed ? 0.95 : 1 }] }]}>
            {status === 'loading' ? (
              <ActivityIndicator color={theme.onTint} />
            ) : (
              <MainIcon
                size={30}
                color={theme.onTint}
                fill={MainIcon === RotateCw ? 'none' : theme.onTint}
                strokeWidth={MainIcon === RotateCw ? 2.4 : 0}
                style={MainIcon === Play ? { marginLeft: 3 } : undefined}
              />
            )}
          </Pressable>
          <IconButton icon={SkipForward} label="Bài kế tiếp" onPress={() => usePlayer.getState().next()} size={30} />
          <View style={{ width: 44 }} />
        </View>

        <View style={styles.bottom}>
          <SaveControl track={track} />
          {credit ? (
            <Text variant="caption" tone="textFaint" center style={{ marginTop: space.md }}>
              {`Nguồn: ${credit}`}
            </Text>
          ) : null}
        </View>
      </View>
    </View>
  );
}

const styles = StyleSheet.create({
  screen: { flex: 1, alignItems: 'center' },
  frame: { flex: 1, paddingHorizontal: SIDE },
  top: { flexDirection: 'row', alignItems: 'center', marginHorizontal: -12, minHeight: 48 },
  artWrap: { flex: 1, alignItems: 'center', justifyContent: 'center', minHeight: 200, paddingVertical: space.lg },
  artShadow: {
    shadowColor: '#000',
    shadowOffset: { width: 0, height: 14 },
    shadowOpacity: 0.32,
    shadowRadius: 26,
    elevation: 14,
  },
  trackTitle: { fontSize: 23, lineHeight: 29, fontWeight: '700', letterSpacing: -0.3 },
  controls: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', marginTop: space.md },
  play: { width: 72, height: 72, borderRadius: 36, alignItems: 'center', justifyContent: 'center' },
  bottom: { marginTop: space.xl, minHeight: 74, justifyContent: 'flex-start' },
  save: {
    minHeight: 50,
    borderRadius: radius.control,
    borderWidth: 1,
    flexDirection: 'row',
    alignItems: 'center',
    justifyContent: 'center',
    gap: space.sm,
    paddingHorizontal: space.lg,
  },
});
