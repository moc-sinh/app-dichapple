import { Tabs } from 'expo-router/js-tabs';

import { useTheme } from '@/theme/useTheme';
import { TabBar } from '@/ui/TabBar';

export default function TabsLayout() {
  const theme = useTheme();
  return (
    <Tabs
      tabBar={(props) => <TabBar {...props} />}
      screenOptions={{ headerShown: false, sceneStyle: { backgroundColor: theme.bg } }}>
      <Tabs.Screen name="index" options={{ title: 'Khám phá' }} />
      <Tabs.Screen name="search" options={{ title: 'Tìm kiếm' }} />
      <Tabs.Screen name="library" options={{ title: 'Thư viện' }} />
    </Tabs>
  );
}
