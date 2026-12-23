import { useRouter } from 'expo-router';
import { Settings2 } from 'lucide-react-native';
import { useCallback, useState } from 'react';
import { FlatList, Pressable, ScrollView, StyleSheet, View } from 'react-native';

import { archivePopular } from '@/music/sources/archive';
import { audiusTrending, GENRES } from '@/music/sources/audius';
import type { Track } from '@/music/types';
import { useLibrary } from '@/state/library';
import { usePlayer } from '@/state/player';
import { gutter, space } from '@/theme/tokens';
import { useAsync } from '@/utils/useAsync';
import { AlbumCard } from '@/ui/AlbumCard';
import { Artwork } from '@/ui/Artwork';
import { Chip, IconButton, SectionTitle } from '@/ui/controls';
import { ScreenHeader } from '@/ui/ScreenHeader';
import { ErrorBlock, SkeletonRows } from '@/ui/states';
import { Text } from '@/ui/Text';
import { TrackRow } from '@/ui/TrackRow';

export default function DiscoverScreen() {
  const router = useRouter();
  const [genre, setGenre] = useState<string | null>(null);
  const trending = useAsync(`trending:${genre ?? ''}`, (signal) => audiusTrending(genre ?? undefined, signal));
  const albums = useAsync('albums:popular', (signal) => archivePopular(signal).then((p) => p.items));
  const recent = useLibrary((s) => s.recent);
  const tracks = trending.data ?? [];

  const renderTrack = useCallback(
    ({ item, index }: { item: Track; index: number }) => (
      <TrackRow track={item} onPress={() => usePlayer.getState().playQueue(tracks, index)} />
    ),
    [tracks],
  );

  const header = (
    <View>
      <ScreenHeader
        title="Dư Âm"
        wordmark
        right={<IconButton icon={Settings2} label="Cài đặt" onPress={() => router.push('/settings')} />}
      />

      {recent.length > 0 ? (
        <>
          <SectionTitle>Nghe tiếp</SectionTitle>
          <ScrollView horizontal showsHorizontalScrollIndicator={false} contentContainerStyle={styles.shelf}>
            {recent.slice(0, 10).map((t, i) => (
              <Pressable
                key={t.key}
                accessibilityRole="button"
                accessibilityLabel={`${t.title}, ${t.artist}`}
                onPress={() => usePlayer.getState().playQueue(recent, i)}
                style={({ pressed }) => ({ width: 104, opacity: pressed ? 0.7 : 1 })}>
                <Artwork uri={t.artwork ?? t.artworkSmall} seed={t.key} size={104} tiles={2} />
                <Text variant="caption" numberOfLines={2} style={{ marginTop: 6 }}>
                  {t.title}
                </Text>
              </Pressable>
            ))}
          </ScrollView>
        </>
      ) : null}

      {albums.error ? null : (
        <>
          <SectionTitle>Album tải tự do</SectionTitle>
          {albums.data ? (
            <ScrollView horizontal showsHorizontalScrollIndicator={false} contentContainerStyle={styles.shelf}>
              {albums.data.map((a) => (
                <AlbumCard key={a.key} album={a} />
              ))}
            </ScrollView>
          ) : (
            <View style={styles.shelfPlaceholder} />
          )}
        </>
      )}

      <SectionTitle>Thịnh hành tuần này</SectionTitle>
      <ScrollView horizontal showsHorizontalScrollIndicator={false} contentContainerStyle={styles.chips}>
        <Chip label="Tất cả" selected={genre === null} onPress={() => setGenre(null)} />
        {GENRES.map((g) => (
          <Chip key={g.id} label={g.label} selected={genre === g.id} onPress={() => setGenre(g.id)} />
        ))}
      </ScrollView>
    </View>
  );

  return (
    <FlatList
      data={trending.loading || trending.error ? [] : tracks}
      keyExtractor={(t) => t.key}
      renderItem={renderTrack}
      ListHeaderComponent={header}
      ListEmptyComponent={
        trending.loading ? (
          <SkeletonRows count={8} />
        ) : trending.error ? (
          <ErrorBlock message={trending.error} onRetry={trending.reload} />
        ) : (
          <ErrorBlock message="Chưa có bài nào thịnh hành ở thể loại này tuần này." onRetry={trending.reload} />
        )
      }
      contentContainerStyle={{ paddingBottom: space.xxl }}
      initialNumToRender={10}
      windowSize={9}
    />
  );
}

const styles = StyleSheet.create({
  shelf: { paddingHorizontal: gutter, gap: space.md },
  shelfPlaceholder: { height: 172 },
  chips: { paddingHorizontal: gutter, gap: space.sm, paddingBottom: space.md },
});
