import type { LucideIcon } from 'lucide-react-native';
import type { ReactNode } from 'react';
import { ActivityIndicator, Pressable, StyleSheet, View, type StyleProp, type ViewStyle } from 'react-native';

import { hit, radius, space } from '@/theme/tokens';
import { useTheme } from '@/theme/useTheme';

import { Text } from './Text';

type ButtonProps = {
  label: string;
  onPress: () => void;
  kind?: 'primary' | 'quiet' | 'danger';
  icon?: LucideIcon;
  busy?: boolean;
  disabled?: boolean;
  style?: StyleProp<ViewStyle>;
};

export function Button({ label, onPress, kind = 'primary', icon: Icon, busy, disabled, style }: ButtonProps) {
  const theme = useTheme();
  const fg = kind === 'primary' ? theme.onTint : kind === 'danger' ? theme.danger : theme.text;
  const bg = kind === 'primary' ? theme.tint : theme.surfaceHi;
  return (
    <Pressable
      accessibilityRole="button"
      accessibilityState={{ disabled: !!disabled, busy: !!busy }}
      disabled={disabled || busy}
      onPress={onPress}
      style={({ pressed }) => [
        styles.button,
        { backgroundColor: bg, opacity: disabled ? 0.45 : pressed ? 0.78 : 1 },
        style,
      ]}>
      {busy ? <ActivityIndicator size="small" color={fg} /> : Icon ? <Icon size={18} color={fg} strokeWidth={2.2} /> : null}
      <Text variant="label" style={{ color: fg }} numberOfLines={1}>
        {label}
      </Text>
    </Pressable>
  );
}

type IconButtonProps = {
  icon: LucideIcon;
  label: string;
  onPress: () => void;
  size?: number;
  color?: string;
  filled?: boolean;
  disabled?: boolean;
};

export function IconButton({ icon: Icon, label, onPress, size = 22, color, filled, disabled }: IconButtonProps) {
  const theme = useTheme();
  return (
    <Pressable
      accessibilityRole="button"
      accessibilityLabel={label}
      disabled={disabled}
      hitSlop={hit}
      onPress={onPress}
      style={({ pressed }) => [
        styles.iconButton,
        filled && { backgroundColor: theme.surfaceHi },
        { opacity: disabled ? 0.35 : pressed ? 0.6 : 1 },
      ]}>
      <Icon size={size} color={color ?? theme.text} strokeWidth={2} />
    </Pressable>
  );
}

type ChipProps = { label: string; selected?: boolean; onPress: () => void; icon?: ReactNode };

export function Chip({ label, selected, onPress, icon }: ChipProps) {
  const theme = useTheme();
  return (
    <Pressable
      accessibilityRole="button"
      accessibilityState={{ selected: !!selected }}
      onPress={onPress}
      style={({ pressed }) => [
        styles.chip,
        {
          backgroundColor: selected ? theme.tint : theme.surface,
          borderColor: selected ? theme.tint : theme.hairline,
          opacity: pressed ? 0.75 : 1,
        },
      ]}>
      {icon}
      <Text variant="label" style={{ color: selected ? theme.onTint : theme.text }}>
        {label}
      </Text>
    </Pressable>
  );
}

export function SectionTitle({ children, action }: { children: string; action?: ReactNode }) {
  return (
    <View style={styles.section}>
      <Text variant="title" accessibilityRole="header" style={{ flex: 1 }}>
        {children}
      </Text>
      {action}
    </View>
  );
}

const styles = StyleSheet.create({
  button: {
    minHeight: 48,
    paddingHorizontal: space.xl,
    borderRadius: radius.control,
    flexDirection: 'row',
    alignItems: 'center',
    justifyContent: 'center',
    gap: space.sm,
  },
  iconButton: { width: 44, height: 44, borderRadius: 22, alignItems: 'center', justifyContent: 'center' },
  chip: {
    minHeight: 40,
    paddingHorizontal: space.lg,
    borderRadius: 10,
    borderWidth: StyleSheet.hairlineWidth * 2,
    flexDirection: 'row',
    alignItems: 'center',
    gap: space.xs + 2,
  },
  section: {
    flexDirection: 'row',
    alignItems: 'center',
    paddingHorizontal: 20,
    marginTop: space.xxl,
    marginBottom: space.md,
    minHeight: 30,
  },
});
