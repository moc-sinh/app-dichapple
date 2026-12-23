import type { ReactNode } from 'react';
import { StyleSheet, View } from 'react-native';
import { useSafeAreaInsets } from 'react-native-safe-area-context';

import { gutter, space } from '@/theme/tokens';

import { Text } from './Text';

type Props = { title: string; wordmark?: boolean; right?: ReactNode; children?: ReactNode };

/** Tiêu đề lớn ở đầu mỗi màn chính, nằm trong vùng an toàn. */
export function ScreenHeader({ title, wordmark, right, children }: Props) {
  const insets = useSafeAreaInsets();
  return (
    <View style={{ paddingTop: insets.top + space.md }}>
      <View style={styles.row}>
        <Text variant={wordmark ? 'wordmark' : 'display'} accessibilityRole="header" style={{ flex: 1 }} numberOfLines={1}>
          {title}
        </Text>
        {right}
      </View>
      {children}
    </View>
  );
}

const styles = StyleSheet.create({
  row: { flexDirection: 'row', alignItems: 'center', paddingLeft: gutter, paddingRight: gutter - 10, minHeight: 48 },
});
