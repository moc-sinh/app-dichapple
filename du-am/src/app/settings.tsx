import Constants from 'expo-constants';
import * as Linking from 'expo-linking';
import { useRouter } from 'expo-router';
import { ChevronLeft, ExternalLink, Trash2 } from 'lucide-react-native';
import { useState, type ReactNode } from 'react';
import { Pressable, ScrollView, StyleSheet, View } from 'react-native';
import { useSafeAreaInsets } from 'react-native-safe-area-context';

import { freeDiskBytes } from '@/state/files';
import { savedBytes, useLibrary } from '@/state/library';
import { gutter, radius, space } from '@/theme/tokens';
import { useTheme } from '@/theme/useTheme';
import { formatBytes } from '@/utils/format';
import { IconButton } from '@/ui/controls';
import { Sheet } from '@/ui/Sheet';
import { Text } from '@/ui/Text';

function Group({ title, children }: { title: string; children: ReactNode }) {
  const theme = useTheme();
  return (
    <View style={{ marginTop: space.xxl }}>
      <Text variant="caption" tone="textSoft" accessibilityRole="header" style={styles.groupTitle}>
        {title}
      </Text>
      <View style={[styles.group, { backgroundColor: theme.surface, borderColor: theme.hairline }]}>{children}</View>
    </View>
  );
}

function Row({ label, value, detail, last }: { label: string; value?: string; detail?: string; last?: boolean }) {
  const theme = useTheme();
  return (
    <View style={[styles.row, !last && { borderBottomColor: theme.hairline, borderBottomWidth: StyleSheet.hairlineWidth }]}>
      <View style={{ flex: 1, gap: 3 }}>
        <Text variant="body">{label}</Text>
        {detail ? (
          <Text variant="sub" tone="textSoft">
            {detail}
          </Text>
        ) : null}
      </View>
      {value ? (
        <Text variant="body" tone="textSoft" tabular>
          {value}
        </Text>
      ) : null}
    </View>
  );
}

function LinkRow({ label, url, last }: { label: string; url: string; last?: boolean }) {
  const theme = useTheme();
  return (
    <Pressable
      accessibilityRole="link"
      onPress={() => Linking.openURL(url).catch(() => undefined)}
      style={({ pressed }) => [
        styles.row,
        !last && { borderBottomColor: theme.hairline, borderBottomWidth: StyleSheet.hairlineWidth },
        { backgroundColor: pressed ? theme.surfaceHi : 'transparent' },
      ]}>
      <Text variant="body" tone="tint" style={{ flex: 1 }}>
        {label}
      </Text>
      <ExternalLink size={18} color={theme.tint} strokeWidth={2} />
    </Pressable>
  );
}

export default function SettingsScreen() {
  const theme = useTheme();
  const router = useRouter();
  const insets = useSafeAreaInsets();
  const saved = useLibrary((s) => s.saved);
  const [confirm, setConfirm] = useState(false);
  const count = Object.keys(saved).length;
  const free = freeDiskBytes();
  const back = () => (router.canGoBack() ? router.back() : router.replace('/'));

  return (
    <ScrollView contentContainerStyle={{ paddingBottom: insets.bottom + space.xxxl }}>
      <View style={[styles.bar, { paddingTop: insets.top + space.xs }]}>
        <IconButton icon={ChevronLeft} label="Quay lại" onPress={back} size={26} />
      </View>
      <Text variant="display" accessibilityRole="header" style={{ paddingHorizontal: gutter }}>
        Cài đặt
      </Text>

      <Group title="BỘ NHỚ">
        <Row label="Nhạc trong máy" value={`${count} bài · ${formatBytes(savedBytes(saved))}`} />
        {free != null ? <Row label="Máy còn trống" value={formatBytes(free)} /> : null}
        <Pressable
          accessibilityRole="button"
          accessibilityState={{ disabled: count === 0 }}
          disabled={count === 0}
          onPress={() => setConfirm(true)}
          style={({ pressed }) => [styles.row, { backgroundColor: pressed ? theme.surfaceHi : 'transparent', opacity: count === 0 ? 0.45 : 1 }]}>
          <Trash2 size={20} color={theme.danger} strokeWidth={2} />
          <Text variant="body" tone="danger">
            Xoá hết nhạc đã lưu
          </Text>
        </Pressable>
      </Group>

      <Group title="NGUỒN NHẠC">
        <Row
          label="Audius"
          detail="Nghe trực tuyến mọi bài công khai. Chỉ lưu về máy được những bài nghệ sĩ tự bật cho tải."
        />
        <Row
          label="Internet Archive"
          detail="Album của các hãng đĩa mạng, phát hành theo giấy phép Creative Commons. Nghe và lưu về máy đều được, luôn kèm tên nghệ sĩ và giấy phép."
        />
        <Row label="Tệp trong máy" detail="Nhạc bạn đã có sẵn. Thêm bằng nút thư mục ở góc màn Thư viện." last />
      </Group>

      <Group title="VÌ SAO CHƯA CÓ SOUNDCLOUD">
        <View style={styles.note}>
          <Text variant="sub" tone="textSoft">
            Điều khoản dành cho nhà phát triển của SoundCloud không cho ứng dụng bên ngoài lưu nhạc về máy hay cho nghe khi
            không có mạng, kể cả với bài người đăng đã bật tải, và cũng không cho làm trình nghe nhạc tổng hợp. Dư Âm vì thế
            dùng những nguồn cho phép các việc đó.
          </Text>
        </View>
        <LinkRow label="Đọc điều khoản API của SoundCloud" url="https://developers.soundcloud.com/docs/api/terms-of-use" last />
      </Group>

      <Group title="GIỚI THIỆU">
        <Row label="Phiên bản" value={Constants.expoConfig?.version ?? '1.0.0'} />
        <LinkRow label="Điều khoản API của Audius" url="https://audius.co/legal/api-terms" />
        <LinkRow label="Điều khoản của Internet Archive" url="https://archive.org/about/terms" />
        <LinkRow label="Giấy phép Creative Commons là gì" url="https://creativecommons.org/licenses/?lang=vi" last />
      </Group>

      {confirm ? (
        <Sheet
          visible
          onClose={() => setConfirm(false)}
          title={`Xoá ${count} bài khỏi máy?`}
          subtitle="Các tệp nhạc đã lưu và đã thêm sẽ bị xoá khỏi ứng dụng. Bài tải từ nguồn mạng có thể tải lại sau."
          actions={[{ label: 'Xoá hết', icon: Trash2, danger: true, onPress: () => useLibrary.getState().removeAllSaved() }]}
        />
      ) : null}
    </ScrollView>
  );
}

const styles = StyleSheet.create({
  bar: { flexDirection: 'row', alignItems: 'center', paddingHorizontal: gutter - 12, minHeight: 48 },
  groupTitle: { paddingHorizontal: gutter + 4, marginBottom: space.sm, letterSpacing: 0.6 },
  group: { marginHorizontal: gutter, borderRadius: radius.control + 2, borderWidth: StyleSheet.hairlineWidth, overflow: 'hidden' },
  row: { minHeight: 54, flexDirection: 'row', alignItems: 'center', gap: space.md, paddingHorizontal: space.lg, paddingVertical: space.md },
  note: { paddingHorizontal: space.lg, paddingTop: space.lg, paddingBottom: space.sm },
});
