import * as Linking from 'expo-linking';
import { AudioLines, ExternalLink, ListEnd, Trash2 } from 'lucide-react-native';
import { memo, useState } from 'react';
import { Pressable, StyleSheet, View } from 'react-native';

import { SOURCE_NAMES, type Track } from '@/music/types';
import { useLibrary } from '@/state/library';
import { usePlayer } from '@/state/player';
import { pressSave, saveLabel, useSaveState } from '@/state/useSaveState';
import { gutter, hit, rowHeight, space } from '@/theme/tokens';
import { useTheme } from '@/theme/useTheme';
import { formatDuration } from '@/utils/format';

import { Artwork } from './Artwork';
import { SaveMark } from './SaveMark';
import { Sheet, type SheetAction } from './Sheet';
import { Text } from './Text';

/** `number`: trong album, mọi bài chung một bìa nên cột đầu là số thứ tự thay vì lặp lại bìa. */
type Props = { track: Track; onPress: () => void; detail?: string; number?: number };

function TrackRowBase({ track, onPress, detail, number }: Props) {
  const theme = useTheme();
  const isCurrent = usePlayer((s) => s.current?.key === track.key);
  const save = useSaveState(track);
  const [menu, setMenu] = useState(false);
  const showMark = track.canDownload || save.state !== 'none';

  const meta = [track.artist, detail ?? formatDuration(track.durationSec)].filter(Boolean).join(' · ');

  const actions: SheetAction[] = [];
  if (save.state === 'saved') {
    actions.push({ label: 'Xoá khỏi máy', icon: Trash2, danger: true, onPress: () => useLibrary.getState().removeSaved(track.key) });
  } else if (track.canDownload && save.state === 'none') {
    actions.push({ label: 'Lưu về máy', icon: ListEnd, onPress: () => pressSave(track, 'none') });
  }
  if (track.pageUrl) {
    actions.push({
      label: `Mở trang gốc trên ${SOURCE_NAMES[track.source]}`,
      icon: ExternalLink,
      onPress: () => Linking.openURL(track.pageUrl!).catch(() => undefined),
    });
  }

  return (
    <View style={styles.row}>
      <Pressable
        accessibilityRole="button"
        accessibilityLabel={`${track.title}, ${track.artist}`}
        accessibilityHint="Phát bài này"
        testID="track-row"
        onPress={onPress}
        onLongPress={actions.length ? () => setMenu(true) : undefined}
        style={({ pressed }) => [styles.main, { backgroundColor: pressed ? theme.surface : 'transparent' }]}>
        {number != null ? (
          <View style={styles.number}>
            {isCurrent ? (
              <AudioLines size={18} color={theme.tint} strokeWidth={2.4} />
            ) : (
              <Text variant="body" tone="textFaint" tabular>
                {number}
              </Text>
            )}
          </View>
        ) : (
          <Artwork uri={track.artworkSmall} seed={track.key} size={48} />
        )}
        <View style={styles.text}>
          <Text variant="headline" numberOfLines={1} style={{ color: isCurrent ? theme.tint : theme.text }}>
            {track.title}
          </Text>
          <View style={styles.meta}>
            {isCurrent && number == null ? <AudioLines size={14} color={theme.tint} strokeWidth={2.4} /> : null}
            <Text variant="sub" tone="textSoft" numberOfLines={1} tabular style={{ flexShrink: 1 }}>
              {meta}
            </Text>
          </View>
        </View>
      </Pressable>
      {showMark ? (
        <Pressable
          accessibilityRole="button"
          accessibilityLabel={save.state === 'saved' ? 'Đã lưu trong máy. Chạm để xoá.' : saveLabel(save)}
          hitSlop={hit}
          testID="save-mark"
          onPress={() => {
            if (pressSave(track, save.state) === 'ask-remove') setMenu(true);
          }}
          style={({ pressed }) => [styles.mark, { opacity: pressed ? 0.55 : 1 }]}>
          <SaveMark state={save.state} fraction={save.fraction} bytes={save.bytes} />
        </Pressable>
      ) : (
        <View style={styles.noMark} />
      )}
      {menu ? (
        <Sheet
          visible
          onClose={() => setMenu(false)}
          title={track.title}
          subtitle={track.artist}
          header={<Artwork uri={track.artworkSmall} seed={track.key} size={48} />}
          actions={actions}
        />
      ) : null}
    </View>
  );
}

export const TrackRow = memo(TrackRowBase);

const styles = StyleSheet.create({
  row: { minHeight: rowHeight, flexDirection: 'row', alignItems: 'center' },
  main: {
    flex: 1,
    minHeight: rowHeight,
    flexDirection: 'row',
    alignItems: 'center',
    gap: space.md,
    paddingLeft: gutter,
    paddingRight: space.sm,
    paddingVertical: space.sm,
  },
  number: { width: 28, alignItems: 'center', justifyContent: 'center' },
  text: { flex: 1, gap: 2 },
  meta: { flexDirection: 'row', alignItems: 'center', gap: 6 },
  mark: { width: 48, height: rowHeight, alignItems: 'center', justifyContent: 'center', marginRight: gutter - 12 },
  noMark: { width: gutter },
});
