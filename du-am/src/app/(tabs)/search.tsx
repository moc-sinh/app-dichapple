import { useLocalSearchParams } from 'expo-router';
import { History, Search as SearchIcon, X } from 'lucide-react-native';
import { useCallback, useEffect, useRef, useState } from 'react';
import { ActivityIndicator, FlatList, Keyboard, Pressable, ScrollView, StyleSheet, TextInput, View } from 'react-native';

import { archiveSearch } from '@/music/sources/archive';
import { audiusSearch, GENRES } from '@/music/sources/audius';
import type { Track } from '@/music/types';
import { useLibrary } from '@/state/library';
import { usePlayer } from '@/state/player';
import { gutter, radius, space } from '@/theme/tokens';
import { useTheme } from '@/theme/useTheme';
import { useAsync } from '@/utils/useAsync';
import { AlbumCard } from '@/ui/AlbumCard';
import { Chip, SectionTitle } from '@/ui/controls';
import { SaveMark } from '@/ui/SaveMark';
import { ScreenHeader } from '@/ui/ScreenHeader';
import { EmptyState, ErrorBlock, SkeletonRows } from '@/ui/states';
import { Text } from '@/ui/Text';
import { TrackRow } from '@/ui/TrackRow';

type TrackResults = { items: Track[]; next: number | null; loading: boolean; more: boolean; error: string | null };
const EMPTY: TrackResults = { items: [], next: null, loading: false, more: false, error: null };

export default function SearchScreen() {
  const theme = useTheme();
  const params = useLocalSearchParams<{ downloadable?: string }>();
  const [text, setText] = useState('');
  const [query, setQuery] = useState('');
  const [onlyDownloadable, setOnlyDownloadable] = useState(params.downloadable === '1');
  const [results, setResults] = useState<TrackResults>(EMPTY);
  const [attempt, setAttempt] = useState(0);
  const searches = useLibrary((s) => s.searches);
  const request = useRef(0);

  useEffect(() => {
    if (params.downloadable === '1') setOnlyDownloadable(true);
  }, [params.downloadable]);

  // Chờ người dùng ngừng gõ một nhịp rồi mới tìm.
  useEffect(() => {
    const timer = setTimeout(() => setQuery(text.trim()), 380);
    return () => clearTimeout(timer);
  }, [text]);

  useEffect(() => {
    if (!query) {
      setResults(EMPTY);
      return;
    }
    const id = ++request.current;
    const controller = new AbortController();
    setResults({ ...EMPTY, loading: true });
    audiusSearch(query, 0, { downloadableOnly: onlyDownloadable }, controller.signal)
      .then((page) => {
        if (id === request.current) setResults({ items: page.items, next: page.next, loading: false, more: false, error: null });
      })
      .catch((e: unknown) => {
        if (id !== request.current || controller.signal.aborted) return;
        const message = e instanceof Error && e.name === 'SourceError' ? e.message : 'Có lỗi khi tìm kiếm. Thử lại sau.';
        setResults({ ...EMPTY, error: message });
      });
    return () => controller.abort();
  }, [query, onlyDownloadable, attempt]);

  const albums = useAsync(query ? `albums:${query}` : null, (signal) => archiveSearch(query, 0, signal).then((p) => p.items));

  const loadMore = useCallback(() => {
    if (results.next == null || results.more || results.loading) return;
    const id = request.current;
    const page = results.next;
    setResults((r) => ({ ...r, more: true }));
    audiusSearch(query, page, { downloadableOnly: onlyDownloadable })
      .then((p) => {
        if (id !== request.current) return;
        setResults((r) => {
          const seen = new Set(r.items.map((t) => t.key));
          return { ...r, items: [...r.items, ...p.items.filter((t) => !seen.has(t.key))], next: p.next, more: false };
        });
      })
      .catch(() => {
        if (id === request.current) setResults((r) => ({ ...r, more: false, next: null }));
      });
  }, [results.next, results.more, results.loading, query, onlyDownloadable]);

  const remember = () => {
    if (query) useLibrary.getState().addSearch(query);
  };

  const play = (index: number) => {
    remember();
    Keyboard.dismiss();
    usePlayer.getState().playQueue(results.items, index);
  };

  const idle = !query;

  const header = (
    <View>
      <ScreenHeader title="Tìm kiếm" />
      <View style={[styles.field, { backgroundColor: theme.surface, borderColor: theme.hairline }]}>
        <SearchIcon size={22} color={theme.textSoft} strokeWidth={2} style={{ flexShrink: 0 }} />
        <TextInput
          value={text}
          onChangeText={setText}
          onSubmitEditing={remember}
          placeholder="Tên bài, nghệ sĩ, thể loại"
          placeholderTextColor={theme.textFaint}
          returnKeyType="search"
          autoCorrect={false}
          autoCapitalize="none"
          selectionColor={theme.tint}
          cursorColor={theme.tint}
          accessibilityLabel="Tìm nhạc"
          style={[styles.input, { color: theme.text }]}
        />
        {text ? (
          <Pressable accessibilityRole="button" accessibilityLabel="Xoá ô tìm" hitSlop={12} onPress={() => setText('')}>
            <X size={20} color={theme.textSoft} strokeWidth={2} />
          </Pressable>
        ) : null}
      </View>
      <View style={styles.filters}>
        <Chip
          label="Chỉ bài tải được"
          selected={onlyDownloadable}
          onPress={() => setOnlyDownloadable((v) => !v)}
          icon={onlyDownloadable ? undefined : <SaveMark state="none" size={18} />}
        />
      </View>

      {idle ? (
        <>
          {searches.length > 0 ? (
            <>
              <SectionTitle
                action={
                  <Pressable accessibilityRole="button" hitSlop={10} onPress={() => useLibrary.getState().clearSearches()}>
                    <Text variant="label" tone="tint">
                      Xoá
                    </Text>
                  </Pressable>
                }>
                Tìm gần đây
              </SectionTitle>
              {searches.map((s) => (
                <Pressable
                  key={s}
                  accessibilityRole="button"
                  onPress={() => setText(s)}
                  style={({ pressed }) => [styles.recent, { backgroundColor: pressed ? theme.surface : 'transparent' }]}>
                  <History size={18} color={theme.textFaint} strokeWidth={2} />
                  <Text variant="body" numberOfLines={1} style={{ flex: 1 }}>
                    {s}
                  </Text>
                </Pressable>
              ))}
            </>
          ) : null}
          <SectionTitle>Gợi ý thể loại</SectionTitle>
          <View style={styles.genreWrap}>
            {GENRES.map((g) => (
              <Chip key={g.id} label={g.label} onPress={() => setText(g.id)} />
            ))}
          </View>
        </>
      ) : (
        <>
          {albums.data && albums.data.length > 0 ? (
            <>
              <SectionTitle>Album tải tự do</SectionTitle>
              <ScrollView
                horizontal
                keyboardShouldPersistTaps="handled"
                showsHorizontalScrollIndicator={false}
                contentContainerStyle={styles.shelf}>
                {albums.data.map((a) => (
                  <AlbumCard key={a.key} album={a} />
                ))}
              </ScrollView>
            </>
          ) : null}
          <SectionTitle>Bài hát</SectionTitle>
        </>
      )}
    </View>
  );

  return (
    <FlatList
      data={idle ? [] : results.items}
      keyExtractor={(t) => t.key}
      renderItem={({ item, index }) => <TrackRow track={item} onPress={() => play(index)} />}
      ListHeaderComponent={header}
      ListEmptyComponent={
        idle ? undefined : results.loading ? (
          <SkeletonRows count={7} />
        ) : results.error ? (
          <ErrorBlock message={results.error} onRetry={() => setAttempt((n) => n + 1)} />
        ) : (
          <EmptyState
            seed={`empty:${query}`}
            title={`Không thấy bài nào cho “${query}”`}
            body={
              onlyDownloadable
                ? 'Đang chỉ hiện bài nghệ sĩ cho phép tải. Tắt bộ lọc để xem cả bài chỉ nghe trực tuyến.'
                : 'Thử tên ngắn hơn, tên nghệ sĩ, hoặc một thể loại như Lo-Fi, Jazz.'
            }
          />
        )
      }
      ListFooterComponent={results.more ? <ActivityIndicator style={{ marginVertical: space.lg }} color={theme.tint} /> : undefined}
      onEndReached={loadMore}
      onEndReachedThreshold={0.6}
      keyboardShouldPersistTaps="handled"
      keyboardDismissMode="on-drag"
      contentContainerStyle={{ paddingBottom: space.xxl }}
    />
  );
}

const styles = StyleSheet.create({
  field: {
    marginHorizontal: gutter,
    marginTop: space.sm,
    height: 50,
    borderRadius: radius.control,
    borderWidth: StyleSheet.hairlineWidth * 2,
    flexDirection: 'row',
    alignItems: 'center',
    gap: space.sm,
    paddingHorizontal: space.lg,
  },
  input: { flex: 1, fontSize: 17, height: 50, padding: 0, outlineStyle: 'none' } as object,
  filters: { flexDirection: 'row', paddingHorizontal: gutter, marginTop: space.md },
  recent: { minHeight: 50, flexDirection: 'row', alignItems: 'center', gap: space.md, paddingHorizontal: gutter },
  genreWrap: { flexDirection: 'row', flexWrap: 'wrap', gap: space.sm, paddingHorizontal: gutter },
  shelf: { paddingHorizontal: gutter, gap: space.md },
});
