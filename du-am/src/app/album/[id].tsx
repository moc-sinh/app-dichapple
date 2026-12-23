import * as Linking from 'expo-linking';
import { useLocalSearchParams, useRouter } from 'expo-router';
import { ChevronLeft, ExternalLink, Play } from 'lucide-react-native';
import { useMemo } from 'react';
import { FlatList, Pressable, StyleSheet, View } from 'react-native';
import { useSafeAreaInsets } from 'react-native-safe-area-context';

import { explainLicense } from '@/music/license';
import { archiveAlbumTracks } from '@/music/sources/archive';
import type { Album } from '@/music/types';
import { useDownloads } from '@/state/downloads';
import { useLibrary } from '@/state/library';
import { usePlayer } from '@/state/player';
import { gutter, space } from '@/theme/tokens';
import { useTheme } from '@/theme/useTheme';
import { useAsync } from '@/utils/useAsync';
import { Artwork } from '@/ui/Artwork';
import { Button, IconButton } from '@/ui/controls';
import { MiniPlayer } from '@/ui/MiniPlayer';
import { SaveMark } from '@/ui/SaveMark';
import { ErrorBlock, SkeletonRows } from '@/ui/states';
import { Text } from '@/ui/Text';
import { TrackRow } from '@/ui/TrackRow';

export default function AlbumScreen() {
  const theme = useTheme();
  const router = useRouter();
  const insets = useSafeAreaInsets();
  const params = useLocalSearchParams<{ id: string; title?: string; artist?: string; license?: string }>();

  const album = useMemo<Album>(
    () => ({
      key: `archive:${params.id}`,
      source: 'archive',
      id: params.id,
      title: params.title || params.id,
      artist: params.artist || 'Nhiều nghệ sĩ',
      artwork: `https://archive.org/services/img/${encodeURIComponent(params.id)}`,
      pageUrl: `https://archive.org/details/${encodeURIComponent(params.id)}`,
      license: params.license || null,
    }),
    [params.id, params.title, params.artist, params.license],
  );

  const { data, loading, error, reload } = useAsync(`album:${album.id}`, (signal) => archiveAlbumTracks(album, signal));
  const tracks = data ?? [];
  const saved = useLibrary((s) => s.saved);
  const active = useDownloads((s) => s.active);
  const license = tracks[0]?.license ?? album.license;
  const pending = tracks.filter((t) => !saved[t.key] && !active[t.key]);
  const allSaved = tracks.length > 0 && tracks.every((t) => saved[t.key]);
  const back = () => (router.canGoBack() ? router.back() : router.replace('/'));

  const header = (
    <View>
      <View style={[styles.bar, { paddingTop: insets.top + space.xs }]}>
        <IconButton icon={ChevronLeft} label="Quay lại" onPress={back} size={26} />
        <View style={{ flex: 1 }} />
        <IconButton
          icon={ExternalLink}
          label="Mở trang album trên Internet Archive"
          onPress={() => Linking.openURL(album.pageUrl).catch(() => undefined)}
          size={20}
        />
      </View>
      <View style={styles.hero}>
        <Artwork uri={album.artwork} seed={album.key} size={132} tiles={2} />
        <View style={{ flex: 1, gap: 4 }}>
          <Text variant="title" numberOfLines={3} accessibilityRole="header">
            {album.title}
          </Text>
          <Text variant="body" tone="textSoft" numberOfLines={2}>
            {album.artist}
          </Text>
          {tracks.length > 0 ? (
            <Text variant="sub" tone="textFaint">{`${tracks.length} bài`}</Text>
          ) : null}
        </View>
      </View>

      {tracks.length > 0 ? (
        <View style={styles.actions}>
          <Button label="Phát tất cả" icon={Play} onPress={() => usePlayer.getState().playQueue(tracks, 0)} style={{ flex: 1 }} />
          <Pressable
            accessibilityRole="button"
            accessibilityState={{ disabled: pending.length === 0 }}
            disabled={pending.length === 0}
            onPress={() => useDownloads.getState().enqueueMany(pending)}
            style={({ pressed }) => [styles.saveAll, { backgroundColor: theme.surfaceHi, opacity: pressed ? 0.75 : 1 }]}>
            <SaveMark state={allSaved ? 'saved' : pending.length === 0 ? 'queued' : 'none'} size={20} />
            <Text variant="label" style={{ color: allSaved ? theme.savedText : theme.text }} numberOfLines={1}>
              {allSaved ? 'Đã lưu cả album' : pending.length === 0 ? 'Đang tải album' : 'Lưu cả album'}
            </Text>
          </Pressable>
        </View>
      ) : null}
    </View>
  );

  const explained = explainLicense(license);

  return (
    <View style={{ flex: 1 }}>
    <FlatList
      style={{ flex: 1 }}
      data={loading || error ? [] : tracks}
      keyExtractor={(t) => t.key}
      renderItem={({ item, index }) => (
        <TrackRow track={item} number={index + 1} onPress={() => usePlayer.getState().playQueue(tracks, index)} />
      )}
      ListHeaderComponent={header}
      ListEmptyComponent={
        loading ? (
          <SkeletonRows count={6} />
        ) : error ? (
          <ErrorBlock message={error} onRetry={reload} />
        ) : (
          <ErrorBlock message="Album này không có tệp MP3 nào để nghe." onRetry={reload} />
        )
      }
      ListFooterComponent={
        tracks.length > 0 ? (
          <View style={[styles.footer, { borderTopColor: theme.hairline }]}>
            <Text variant="sub" tone="textSoft">
              {license ? `Giấy phép ${license}. ` : ''}
              {explained ?? 'Xem điều kiện sử dụng trên trang gốc của album.'}
            </Text>
            <Text variant="sub" tone="textFaint" style={{ marginTop: 6 }}>
              Lưu trữ tại Internet Archive, bộ sưu tập Netlabels.
            </Text>
          </View>
        ) : undefined
      }
      contentContainerStyle={{ paddingBottom: space.xxl }}
    />
    <View style={{ backgroundColor: theme.surface, paddingBottom: insets.bottom }}>
      <MiniPlayer />
    </View>
    </View>
  );
}

const styles = StyleSheet.create({
  bar: { flexDirection: 'row', alignItems: 'center', paddingHorizontal: gutter - 12, minHeight: 48 },
  hero: { flexDirection: 'row', gap: space.lg, paddingHorizontal: gutter, paddingTop: space.sm, alignItems: 'center' },
  actions: { flexDirection: 'row', gap: space.md, paddingHorizontal: gutter, marginTop: space.xl, marginBottom: space.md },
  saveAll: {
    flex: 1,
    minHeight: 48,
    borderRadius: 12,
    flexDirection: 'row',
    alignItems: 'center',
    justifyContent: 'center',
    gap: space.sm,
    paddingHorizontal: space.md,
  },
  footer: { marginTop: space.xl, marginHorizontal: gutter, paddingTop: space.lg, borderTopWidth: StyleSheet.hairlineWidth },
});
