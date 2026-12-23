import { Image } from 'expo-image';
import { memo, useState } from 'react';
import { View } from 'react-native';

import { radius } from '@/theme/tokens';

import { TileArt } from './TileArt';

type Props = { uri: string | null; seed: string; size: number; tiles?: number; corner?: number };

/**
 * Bìa thật khi có. Trong lúc bìa đang tải, khi không có bìa hoặc tải lỗi thì hiện
 * viên gạch riêng của bài đó. Bìa không bao giờ bị phủ màu.
 */
function ArtworkBase({ uri, seed, size, tiles = 1, corner = radius.art }: Props) {
  const [status, setStatus] = useState<'loading' | 'ready' | 'failed'>('loading');
  const [shownUri, setShownUri] = useState(uri);
  if (shownUri !== uri) {
    setShownUri(uri);
    setStatus('loading');
  }
  if (!uri || status === 'failed') return <TileArt seed={seed} size={size} tiles={tiles} corner={corner} />;
  return (
    <View style={{ width: size, height: size, borderRadius: corner, overflow: 'hidden' }}>
      {status === 'loading' ? <TileArt seed={seed} size={size} tiles={tiles} corner={0} /> : null}
      <Image
        source={{ uri }}
        style={{ position: 'absolute', left: 0, top: 0, width: size, height: size }}
        contentFit="cover"
        transition={160}
        recyclingKey={uri}
        onLoad={() => setStatus('ready')}
        onError={() => setStatus('failed')}
        accessible={false}
      />
    </View>
  );
}

export const Artwork = memo(ArtworkBase);
