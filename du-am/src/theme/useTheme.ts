import { useColorScheme } from 'react-native';

import { palettes, type Palette, type Scheme } from './tokens';

export function useScheme(): Scheme {
  return useColorScheme() === 'light' ? 'light' : 'dark';
}

export function useTheme(): Palette {
  return palettes[useScheme()];
}
