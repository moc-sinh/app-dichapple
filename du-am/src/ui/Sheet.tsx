import type { LucideIcon } from 'lucide-react-native';
import type { ReactNode } from 'react';
import { Modal, Pressable, StyleSheet, View } from 'react-native';
import { useSafeAreaInsets } from 'react-native-safe-area-context';

import { gutter, radius, space } from '@/theme/tokens';
import { useTheme } from '@/theme/useTheme';

import { Text } from './Text';

export type SheetAction = { label: string; icon?: LucideIcon; onPress: () => void; danger?: boolean };

type Props = { visible: boolean; onClose: () => void; title: string; subtitle?: string; actions: SheetAction[]; header?: ReactNode };

/** Bảng chọn trượt lên từ đáy cho các việc phụ của một bài. Chạm ra ngoài hoặc nút Back để đóng. */
export function Sheet({ visible, onClose, title, subtitle, actions, header }: Props) {
  const theme = useTheme();
  const insets = useSafeAreaInsets();
  return (
    <Modal visible={visible} transparent animationType="slide" onRequestClose={onClose} statusBarTranslucent>
      <Pressable style={[styles.scrim, { backgroundColor: theme.scrim }]} onPress={onClose} accessibilityLabel="Đóng" />
      <View
        accessibilityViewIsModal
        style={[styles.panel, { backgroundColor: theme.surface, paddingBottom: Math.max(insets.bottom, space.lg) }]}>
        <View style={[styles.grabber, { backgroundColor: theme.hairline }]} />
        <View style={styles.head}>
          {header}
          <View style={{ flex: 1 }}>
            <Text variant="headline" numberOfLines={2}>
              {title}
            </Text>
            {subtitle ? (
              <Text variant="sub" tone="textSoft" numberOfLines={2} style={{ marginTop: 2 }}>
                {subtitle}
              </Text>
            ) : null}
          </View>
        </View>
        {actions.map((a) => {
          const color = a.danger ? theme.danger : theme.text;
          const Icon = a.icon;
          return (
            <Pressable
              key={a.label}
              accessibilityRole="button"
              onPress={() => {
                onClose();
                a.onPress();
              }}
              style={({ pressed }) => [styles.action, { backgroundColor: pressed ? theme.surfaceHi : 'transparent' }]}>
              {Icon ? <Icon size={20} color={color} strokeWidth={2} /> : null}
              <Text variant="body" style={{ color }}>
                {a.label}
              </Text>
            </Pressable>
          );
        })}
      </View>
    </Modal>
  );
}

const styles = StyleSheet.create({
  scrim: { flex: 1 },
  panel: {
    position: 'absolute',
    left: 0,
    right: 0,
    bottom: 0,
    borderTopLeftRadius: radius.sheet,
    borderTopRightRadius: radius.sheet,
    paddingTop: space.sm,
  },
  grabber: { alignSelf: 'center', width: 36, height: 4, borderRadius: 2, marginBottom: space.md },
  head: { flexDirection: 'row', alignItems: 'center', gap: space.md, paddingHorizontal: gutter, paddingBottom: space.md },
  action: { minHeight: 54, flexDirection: 'row', alignItems: 'center', gap: space.lg, paddingHorizontal: gutter },
});
