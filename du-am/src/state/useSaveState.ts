import * as Haptics from 'expo-haptics';

import type { Track } from '@/music/types';
import type { SaveState } from '@/ui/SaveMark';

import { useDownloads } from './downloads';
import { useLibrary } from './library';

export type SaveInfo = { state: SaveState; fraction: number | null; bytes: number; error?: string };

export function useSaveState(track: Track): SaveInfo {
  const saved = useLibrary((s) => !!s.saved[track.key]);
  const active = useDownloads((s) => s.active[track.key]);
  if (saved) return { state: 'saved', fraction: 1, bytes: 0 };
  if (active) return { state: active.state, fraction: active.fraction, bytes: active.bytes, error: active.error };
  return { state: 'none', fraction: null, bytes: 0 };
}

function tick() {
  Haptics.impactAsync(Haptics.ImpactFeedbackStyle.Light).catch(() => undefined);
}

/** Một chạm vào dấu lưu: tải, huỷ tải, hoặc thử lại. Bài đã lưu thì để nơi gọi hỏi lại trước khi xoá. */
export function pressSave(track: Track, state: SaveState): 'ask-remove' | 'done' {
  const downloads = useDownloads.getState();
  if (state === 'saved') return 'ask-remove';
  if (state === 'none') {
    tick();
    downloads.enqueue(track);
  } else if (state === 'error') {
    tick();
    downloads.retry(track.key);
  } else {
    downloads.cancel(track.key);
  }
  return 'done';
}

export function saveLabel(info: SaveInfo): string {
  switch (info.state) {
    case 'saved':
      return 'Đã lưu trong máy';
    case 'queued':
      return 'Đang chờ tải';
    case 'running':
      return info.fraction != null ? `Đang tải ${Math.round(info.fraction * 100)}%` : 'Đang tải';
    case 'error':
      return 'Tải lại';
    default:
      return 'Lưu về máy';
  }
}
