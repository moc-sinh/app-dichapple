import { useRouter } from 'expo-router';
import { FolderPlus, Play, Shuffle, X } from 'lucide-react-native';
import { useMemo, useState } from 'react';
import { FlatList, Pressable, StyleSheet, View } from 'react-native';

import type { Track } from '@/music/types';
import { useDownloads, type ActiveDownload } from '@/state/downloads';
import { savedBytes, savedList, useLibrary } from '@/state/library';
import { usePlayer } from '@/state/player';
import { gutter, hit, rowHeight, space } from '@/theme/tokens';
import { useTheme } from '@/theme/useTheme';
import { formatBytes } from '@/utils/format';
import { Artwork } from '@/ui/Artwork';
import { Button, IconButton, SectionTitle } from '@/ui/controls';
import { SaveMark } from '@/ui/SaveMark';
import { ScreenHeader } from '@/ui/ScreenHeader';
import { EmptyState } from '@/ui/states';
import { Text } from '@/ui/Text';
import { TrackRow } from '@/ui/TrackRow';

function shuffled<T>(items: T[]): T[] {
  const out = items.slice();
  for (let i = out.length - 1; i > 0; i--) {
    const j = Math.floor(Math.random() * (i + 1));
    [out[i], out[j]] = [out[j], out[i]];
  }
  return out;
}

function DownloadRow({ item }: { item: ActiveDownload }) {
  const theme = useTheme();
  const failed = item.state === 'error';
  const detail = failed
    ? (item.error ?? 'Tải chưa xong.')
    : item.state === 'queued'
      ? 'Đang chờ đến lượt'
      : item.fraction != null
        ? `${Math.round(item.fraction * 100)}% · ${formatBytes(item.bytes)}`
        : formatBytes(item.bytes);
  return (
    <View style={styles.downloadRow}>
      <Artwork uri={item.track.artworkSmall} seed={item.track.key} size={48} />
      <View style={{ flex: 1, gap: 2 }}>
        <Text variant="headline" numberOfLines={1}>
          {item.track.title}
        </Text>
        <Text variant="sub" tone={failed ? 'danger' : 'textSoft'} numberOfLines={1} tabular>
          {detail}
        </Text>
      </View>
      {failed ? (
        <Pressable
          accessibilityRole="button"
          accessibilityLabel="Tải lại"
          hitSlop={hit}
          onPress={() => useDownloads.getState().retry(item.track.key)}
          style={styles.downloadButton}>
          <SaveMark state="error" />
        </Pressable>
      ) : (
        <View style={styles.downloadButton}>
          <SaveMark state={item.state} fraction={item.fraction} bytes={item.bytes} />
        </View>
      )}
      <Pressable
        accessibilityRole="button"
        accessibilityLabel="Huỷ tải"
        hitSlop={hit}
        onPress={() => useDownloads.getState().cancel(item.track.key)}
        style={styles.downloadButton}>
        <X size={20} color={theme.textSoft} strokeWidth={2} />
      </Pressable>
    </View>
  );
}

export default function LibraryScreen() {
  const router = useRouter();
  const saved = useLibrary((s) => s.saved);
  const active = useDownloads((s) => s.active);
  const order = useDownloads((s) => s.order);
  const [importing, setImporting] = useState(false);

  const entries = useMemo(() => savedList(saved), [saved]);
  const tracks = useMemo<Track[]>(() => entries.map((e) => e.track), [entries]);
  const downloading = order.map((k) => active[k]).filter(Boolean);

  const importFiles = async () => {
    setImporting(true);
    try {
      await useLibrary.getState().importFromDevice();
    } catch {
      // Người dùng đóng trình chọn tệp hoặc máy từ chối quyền: giữ nguyên thư viện.
    } finally {
      setImporting(false);
    }
  };

  const header = (
    <View>
      <ScreenHeader
        title="Thư viện"
        right={<IconButton icon={FolderPlus} label="Thêm tệp nhạc từ máy" onPress={importFiles} disabled={importing} />}
      />
      {downloading.length > 0 ? (
        <>
          <SectionTitle>{`Đang tải (${downloading.length})`}</SectionTitle>
          {downloading.map((d) => (
            <DownloadRow key={d.track.key} item={d} />
          ))}
        </>
      ) : null}
      {entries.length > 0 ? (
        <>
          <SectionTitle>Trong máy</SectionTitle>
          <Text variant="sub" tone="textSoft" tabular style={styles.summary}>
            {`${entries.length} bài · ${formatBytes(savedBytes(saved))} · nghe được khi không có mạng`}
          </Text>
          <View style={styles.actions}>
            <Button label="Phát tất cả" icon={Play} onPress={() => usePlayer.getState().playQueue(tracks, 0)} style={{ flex: 1 }} />
            <Button
              label="Trộn bài"
              kind="quiet"
              icon={Shuffle}
              onPress={() => usePlayer.getState().playQueue(shuffled(tracks), 0)}
              style={{ flex: 1 }}
            />
          </View>
        </>
      ) : null}
    </View>
  );

  return (
    <FlatList
      data={entries}
      keyExtractor={(e) => e.track.key}
      renderItem={({ item, index }) => (
        <TrackRow
          track={item.track}
          detail={item.track.source === 'local' ? formatBytes(item.bytes) : undefined}
          onPress={() => usePlayer.getState().playQueue(tracks, index)}
        />
      )}
      ListHeaderComponent={header}
      ListEmptyComponent={
        downloading.length > 0 ? undefined : (
          <EmptyState
            seed="thu-vien-trong"
            title="Chưa có bài nào trong máy"
            body="Bài có ô vuông mũi tên là bài được phép tải. Chạm vào ô đó một lần, bài sẽ nằm ở đây và nghe được cả khi mất mạng.">
            <Button
              label="Tìm bài tải được"
              onPress={() => router.navigate({ pathname: '/search', params: { downloadable: '1' } })}
            />
            <Button label="Thêm tệp nhạc từ máy" kind="quiet" icon={FolderPlus} onPress={importFiles} busy={importing} />
          </EmptyState>
        )
      }
      contentContainerStyle={{ paddingBottom: space.xxl }}
    />
  );
}

const styles = StyleSheet.create({
  summary: { paddingHorizontal: gutter, marginTop: -space.sm },
  actions: { flexDirection: 'row', gap: space.md, paddingHorizontal: gutter, marginTop: space.lg, marginBottom: space.md },
  downloadRow: {
    minHeight: rowHeight,
    flexDirection: 'row',
    alignItems: 'center',
    gap: space.md,
    paddingLeft: gutter,
    paddingRight: gutter - 12,
  },
  downloadButton: { width: 40, height: 48, alignItems: 'center', justifyContent: 'center' },
});
