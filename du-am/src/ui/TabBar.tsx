import type { BottomTabBarProps } from 'expo-router/js-tabs';
import { Compass, Library, Search, type LucideIcon } from 'lucide-react-native';
import { Pressable, StyleSheet, View } from 'react-native';
import { useSafeAreaInsets } from 'react-native-safe-area-context';

import { useTheme } from '@/theme/useTheme';

import { MiniPlayer } from './MiniPlayer';
import { Text } from './Text';

const TABS: Record<string, { label: string; icon: LucideIcon }> = {
  index: { label: 'Khám phá', icon: Compass },
  search: { label: 'Tìm kiếm', icon: Search },
  library: { label: 'Thư viện', icon: Library },
};

export const TAB_BAR_HEIGHT = 58;

export function TabBar({ state, emitter, navigateToTab }: BottomTabBarProps) {
  const theme = useTheme();
  const insets = useSafeAreaInsets();
  return (
    <View style={{ backgroundColor: theme.surface }}>
      <MiniPlayer />
      <View
        accessibilityRole="tablist"
        style={[styles.bar, { borderTopColor: theme.hairline, paddingBottom: insets.bottom, height: TAB_BAR_HEIGHT + insets.bottom }]}>
        {state.routes.map((route, i) => {
          const tab = TABS[route.name];
          if (!tab) return null;
          const focused = state.index === i;
          const color = focused ? theme.tint : theme.textFaint;
          const Icon = tab.icon;
          return (
            <Pressable
              key={route.key}
              accessibilityRole="tab"
              accessibilityState={{ selected: focused }}
              accessibilityLabel={tab.label}
              onPress={() => {
                const event = emitter.emit({ type: 'tabPress', target: route.key, canPreventDefault: true });
                if (!focused && !event.defaultPrevented) navigateToTab(route.key);
              }}
              style={({ pressed }) => [styles.item, { opacity: pressed ? 0.6 : 1 }]}>
              <Icon size={23} color={color} strokeWidth={focused ? 2.4 : 2} />
              <Text variant="caption" style={{ color, fontWeight: focused ? '700' : '500' }} maxFontSizeMultiplier={1.2}>
                {tab.label}
              </Text>
            </Pressable>
          );
        })}
      </View>
    </View>
  );
}

const styles = StyleSheet.create({
  bar: { flexDirection: 'row', borderTopWidth: StyleSheet.hairlineWidth },
  item: { flex: 1, alignItems: 'center', justifyContent: 'center', gap: 3, minHeight: 48 },
});
