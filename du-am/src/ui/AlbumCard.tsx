import { useRouter } from 'expo-router';
import { memo } from 'react';
import { Pressable, View } from 'react-native';

import type { Album } from '@/music/types';
import { space } from '@/theme/tokens';

import { Artwork } from './Artwork';
import { Text } from './Text';

export const ALBUM_CARD_WIDTH = 132;

function AlbumCardBase({ album }: { album: Album }) {
  const router = useRouter();
  return (
    <Pressable
      accessibilityRole="button"
      accessibilityLabel={`Album ${album.title}, ${album.artist}`}
      testID="album-card"
      onPress={() =>
        router.push({
          pathname: '/album/[id]',
          params: { id: album.id, title: album.title, artist: album.artist, license: album.license ?? '' },
        })
      }
      style={({ pressed }) => ({ width: ALBUM_CARD_WIDTH, opacity: pressed ? 0.7 : 1 })}>
      <Artwork uri={album.artwork} seed={album.key} size={ALBUM_CARD_WIDTH} tiles={2} />
      <View style={{ marginTop: space.sm, gap: 1 }}>
        <Text variant="label" numberOfLines={1}>
          {album.title}
        </Text>
        <Text variant="caption" tone="textSoft" numberOfLines={1}>
          {album.artist}
        </Text>
      </View>
    </Pressable>
  );
}

export const AlbumCard = memo(AlbumCardBase);
