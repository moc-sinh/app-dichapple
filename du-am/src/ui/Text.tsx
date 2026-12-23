import { Platform, Text as RNText, type TextProps, type TextStyle } from 'react-native';

import { displayFont } from '@/theme/tokens';
import { useTheme } from '@/theme/useTheme';
import type { Palette } from '@/theme/tokens';

const body = Platform.OS === 'ios' ? 17 : 16;

/**
 * Chữ của hệ điều hành cho mọi thứ người dùng đọc và bấm (tên bài có thể là bất kỳ ngôn ngữ nào);
 * Josefin Sans chỉ dùng cho tiếng nói của chính ứng dụng ở cỡ lớn.
 */
const variants = {
  display: { fontFamily: displayFont, fontSize: 34, lineHeight: 42, letterSpacing: -0.4 },
  wordmark: { fontFamily: displayFont, fontSize: 30, lineHeight: 38, letterSpacing: 0.2 },
  title: { fontSize: 20, lineHeight: 26, fontWeight: '700', letterSpacing: -0.2 },
  headline: { fontSize: body, lineHeight: 22, fontWeight: '600' },
  body: { fontSize: body, lineHeight: 23, fontWeight: '400' },
  sub: { fontSize: 14, lineHeight: 19, fontWeight: '400' },
  label: { fontSize: 15, lineHeight: 20, fontWeight: '600' },
  caption: { fontSize: 12.5, lineHeight: 16, fontWeight: '500' },
} satisfies Record<string, TextStyle>;

export type TextVariant = keyof typeof variants;
type Tone = 'text' | 'textSoft' | 'textFaint' | 'tint' | 'onTint' | 'savedText' | 'onSaved' | 'danger';

type Props = TextProps & { variant?: TextVariant; tone?: Tone; tabular?: boolean; center?: boolean };

export function Text({ variant = 'body', tone = 'text', tabular, center, style, ...rest }: Props) {
  const theme = useTheme();
  return (
    <RNText
      maxFontSizeMultiplier={variant === 'display' || variant === 'wordmark' ? 1.25 : 1.5}
      {...rest}
      style={[
        variants[variant],
        { color: theme[tone as keyof Palette] },
        tabular && { fontVariant: ['tabular-nums'] },
        center && { textAlign: 'center' },
        style,
      ]}
    />
  );
}
