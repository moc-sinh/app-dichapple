import type { Track } from '@/music/types';

jest.mock('@react-native-async-storage/async-storage', () =>
  require('@react-native-async-storage/async-storage/jest/async-storage-mock'),
);

type Pending = {
  key: string;
  url: string;
  onProgress: (fraction: number | null, bytes: number) => void;
  resolve: (file: { relPath: string; bytes: number }) => void;
  reject: (error: Error) => void;
  cancelled: boolean;
};

const pending: Pending[] = [];
const removed: string[] = [];

jest.mock('@/state/files', () => {
  class DownloadCancelled extends Error {}
  return {
    DownloadCancelled,
    canSaveFiles: true,
    fileExists: () => true,
    uriFor: (relPath: string) => `file:///docs/${relPath}`,
    removeStored: (relPath: string) => {
      removed.push(relPath);
    },
    importAudioFiles: async () => [],
    startDownload: (key: string, url: string, onProgress: Pending['onProgress']) => {
      const entry = { key, url, onProgress, cancelled: false } as Pending;
      const done = new Promise<{ relPath: string; bytes: number }>((resolve, reject) => {
        entry.resolve = resolve;
        entry.reject = reject;
      });
      pending.push(entry);
      return {
        done,
        cancel: () => {
          entry.cancelled = true;
          entry.reject(new DownloadCancelled());
        },
      };
    },
  };
});

import { useDownloads } from '@/state/downloads';
import { savedBytes, savedList, useLibrary } from '@/state/library';

const track = (n: number, patch: Partial<Track> = {}): Track => ({
  key: `archive:album/${n}.mp3`,
  source: 'archive',
  id: `album/${n}.mp3`,
  title: `Bài ${n}`,
  artist: 'Nghệ sĩ',
  durationSec: 180,
  artwork: null,
  artworkSmall: null,
  genre: null,
  pageUrl: 'https://archive.org/details/album',
  license: 'CC BY 4.0',
  canDownload: true,
  plays: null,
  ...patch,
});

const flush = () => new Promise((r) => setTimeout(r, 0));
const find = (key: string) => pending.find((p) => p.key === key)!;

beforeEach(() => {
  pending.length = 0;
  removed.length = 0;
  useDownloads.setState({ active: {}, order: [] });
  useLibrary.setState({ saved: {}, recent: [], searches: [] });
});

describe('hàng đợi tải', () => {
  it('chạy tối đa hai bài cùng lúc, bài sau xếp hàng', () => {
    useDownloads.getState().enqueueMany([track(1), track(2), track(3)]);
    const { active } = useDownloads.getState();
    expect(active[track(1).key].state).toBe('running');
    expect(active[track(2).key].state).toBe('running');
    expect(active[track(3).key].state).toBe('queued');
    expect(pending).toHaveLength(2);
    expect(pending[0].url).toBe('https://archive.org/download/album/1.mp3');
  });

  it('tải xong thì bài vào thư viện và bài đang chờ được chạy', async () => {
    useDownloads.getState().enqueueMany([track(1), track(2), track(3)]);
    find(track(1).key).onProgress(0.5, 2_000_000);
    expect(useDownloads.getState().active[track(1).key]).toMatchObject({ fraction: 0.5, bytes: 2_000_000 });

    find(track(1).key).resolve({ relPath: 'music/a/1.mp3', bytes: 4_000_000 });
    await flush();

    expect(useLibrary.getState().saved[track(1).key]).toMatchObject({ relPath: 'music/a/1.mp3', bytes: 4_000_000 });
    expect(useDownloads.getState().active[track(1).key]).toBeUndefined();
    expect(useDownloads.getState().active[track(3).key].state).toBe('running');
    expect(pending).toHaveLength(3);
  });

  it('không tải bài không được phép, bài đã lưu hay bài đang tải', async () => {
    useDownloads.getState().enqueue(track(1, { canDownload: false }));
    expect(useDownloads.getState().order).toHaveLength(0);

    useDownloads.getState().enqueue(track(2));
    useDownloads.getState().enqueue(track(2));
    expect(pending).toHaveLength(1);

    find(track(2).key).resolve({ relPath: 'music/a/2.mp3', bytes: 1 });
    await flush();
    useDownloads.getState().enqueue(track(2));
    expect(pending).toHaveLength(1);
  });

  it('mất mạng giữa chừng thì báo lỗi và thử lại được', async () => {
    useDownloads.getState().enqueue(track(1));
    find(track(1).key).reject(new Error('network'));
    await flush();
    expect(useDownloads.getState().active[track(1).key]).toMatchObject({ state: 'error' });
    expect(useDownloads.getState().active[track(1).key].error).toMatch(/Tải chưa xong/);
    expect(useLibrary.getState().saved[track(1).key]).toBeUndefined();

    useDownloads.getState().retry(track(1).key);
    expect(useDownloads.getState().active[track(1).key].state).toBe('running');
    expect(pending).toHaveLength(2);
  });

  it('huỷ thì bỏ khỏi hàng đợi, không báo lỗi và nhường chỗ cho bài kế', async () => {
    useDownloads.getState().enqueueMany([track(1), track(2), track(3)]);
    useDownloads.getState().cancel(track(1).key);
    await flush();
    expect(find(track(1).key).cancelled).toBe(true);
    expect(useDownloads.getState().active[track(1).key]).toBeUndefined();
    expect(useDownloads.getState().order).toEqual([track(2).key, track(3).key]);
    expect(useDownloads.getState().active[track(3).key].state).toBe('running');
  });
});

describe('thư viện', () => {
  it('xoá một bài thì xoá cả tệp', () => {
    useLibrary.getState().addSaved({ track: track(1), relPath: 'music/a/1.mp3', bytes: 10, savedAt: 1 });
    useLibrary.getState().removeSaved(track(1).key);
    expect(removed).toEqual(['music/a/1.mp3']);
    expect(useLibrary.getState().saved).toEqual({});
  });

  it('xoá hết, tính dung lượng và xếp bài mới lên đầu', () => {
    useLibrary.getState().addSaved({ track: track(1), relPath: 'music/a/1.mp3', bytes: 10, savedAt: 1 });
    useLibrary.getState().addSaved({ track: track(2), relPath: 'music/a/2.mp3', bytes: 32, savedAt: 2 });
    const { saved } = useLibrary.getState();
    expect(savedBytes(saved)).toBe(42);
    expect(savedList(saved).map((e) => e.track.title)).toEqual(['Bài 2', 'Bài 1']);
    useLibrary.getState().removeAllSaved();
    expect(removed.sort()).toEqual(['music/a/1.mp3', 'music/a/2.mp3']);
    expect(useLibrary.getState().saved).toEqual({});
  });

  it('nghe gần đây và tìm gần đây không lặp, có giới hạn', () => {
    for (let i = 0; i < 25; i++) useLibrary.getState().addRecent(track(i));
    useLibrary.getState().addRecent(track(10));
    const { recent } = useLibrary.getState();
    expect(recent).toHaveLength(20);
    expect(recent[0].key).toBe(track(10).key);
    expect(recent.filter((t) => t.key === track(10).key)).toHaveLength(1);

    ['Piano', 'jazz', '  ', 'piano', 'lofi'].forEach((q) => useLibrary.getState().addSearch(q));
    expect(useLibrary.getState().searches).toEqual(['lofi', 'piano', 'jazz']);
    useLibrary.getState().clearSearches();
    expect(useLibrary.getState().searches).toEqual([]);
  });
});
