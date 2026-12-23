import { create } from 'zustand';

import { downloadUrlFor } from '@/music/resolve';
import type { Track } from '@/music/types';

import { DownloadCancelled, startDownload, type DownloadHandle } from './files';
import { useLibrary } from './library';

export type ActiveDownload = {
  track: Track;
  state: 'queued' | 'running' | 'error';
  /** 0..1, hoặc null khi máy chủ không cho biết dung lượng. */
  fraction: number | null;
  bytes: number;
  error?: string;
};

type DownloadsState = {
  active: Record<string, ActiveDownload>;
  order: string[];
  enqueue: (track: Track) => void;
  enqueueMany: (tracks: Track[]) => void;
  cancel: (key: string) => void;
  retry: (key: string) => void;
};

const MAX_PARALLEL = 2;
const handles = new Map<string, DownloadHandle>();

export const useDownloads = create<DownloadsState>()((set, get) => {
  const patch = (key: string, change: Partial<ActiveDownload>) =>
    set((s) => (s.active[key] ? { active: { ...s.active, [key]: { ...s.active[key], ...change } } } : s));

  const drop = (key: string) =>
    set((s) => {
      const { [key]: _gone, ...rest } = s.active;
      return { active: rest, order: s.order.filter((k) => k !== key) };
    });

  const pump = () => {
    const { active, order } = get();
    let running = order.filter((k) => active[k]?.state === 'running').length;
    for (const key of order) {
      if (running >= MAX_PARALLEL) break;
      const item = active[key];
      if (!item || item.state !== 'queued') continue;
      const url = downloadUrlFor(item.track);
      if (!url) {
        patch(key, { state: 'error', error: 'Bài này không cho phép tải về.' });
        continue;
      }
      running += 1;
      patch(key, { state: 'running', fraction: 0, bytes: 0 });
      let handle: DownloadHandle;
      try {
        handle = startDownload(key, url, (fraction, bytes) => patch(key, { fraction, bytes }));
      } catch {
        patch(key, { state: 'error', error: 'Không ghi được vào bộ nhớ máy.' });
        continue;
      }
      handles.set(key, handle);
      handle.done
        .then((file) => {
          handles.delete(key);
          useLibrary.getState().addSaved({ track: item.track, relPath: file.relPath, bytes: file.bytes, savedAt: Date.now() });
          drop(key);
        })
        .catch((e) => {
          handles.delete(key);
          if (e instanceof DownloadCancelled || !get().active[key]) drop(key);
          else patch(key, { state: 'error', error: 'Tải chưa xong. Kiểm tra mạng rồi thử lại.' });
        })
        .finally(pump);
    }
  };

  const add = (track: Track) => {
    if (!track.canDownload || get().active[track.key] || useLibrary.getState().saved[track.key]) return;
    set((s) => ({
      active: { ...s.active, [track.key]: { track, state: 'queued', fraction: null, bytes: 0 } },
      order: [...s.order, track.key],
    }));
  };

  return {
    active: {},
    order: [],
    enqueue: (track) => {
      add(track);
      pump();
    },
    enqueueMany: (tracks) => {
      tracks.forEach(add);
      pump();
    },
    cancel: (key) => {
      const handle = handles.get(key);
      if (handle) handle.cancel();
      drop(key);
      pump();
    },
    retry: (key) => {
      patch(key, { state: 'queued', fraction: null, bytes: 0, error: undefined });
      pump();
    },
  };
});
