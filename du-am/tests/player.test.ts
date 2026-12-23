import type { Track } from '@/music/types';

jest.mock('@react-native-async-storage/async-storage', () =>
  require('@react-native-async-storage/async-storage/jest/async-storage-mock'),
);

jest.mock('@/state/files', () => ({
  DownloadCancelled: class extends Error {},
  canSaveFiles: true,
  fileExists: () => true,
  uriFor: (relPath: string) => `file:///docs/${relPath}`,
  removeStored: () => undefined,
  importAudioFiles: async () => [],
  startDownload: () => ({ done: new Promise(() => undefined), cancel: () => undefined }),
}));

type Status = { playing?: boolean; currentTime?: number; duration?: number; didJustFinish?: boolean; error?: string };
// Máy phát chỉ đăng ký người nghe một lần cho cả vòng đời ứng dụng, nên giữ lại ở đây.
let mockListener: ((s: object) => void) | null = null;
const mockEngine = {
  replace: jest.fn(),
  play: jest.fn(),
  pause: jest.fn(),
  seekTo: jest.fn().mockResolvedValue(undefined),
  setActiveForLockScreen: jest.fn(),
  addListener: jest.fn((_event: string, listener: (s: object) => void) => {
    mockListener = listener;
  }),
};
const emit = (s: Status) => {
  mockListener!({ playing: false, currentTime: 0, duration: 0, didJustFinish: false, ...s });
};

jest.mock('expo-audio', () => ({
  createAudioPlayer: () => mockEngine,
  setAudioModeAsync: jest.fn().mockResolvedValue(undefined),
}));

import { useLibrary } from '@/state/library';
import { usePlayer } from '@/state/player';

const track = (n: number, patch: Partial<Track> = {}): Track => ({
  key: `audius:t${n}`,
  source: 'audius',
  id: `t${n}`,
  title: `Bài ${n}`,
  artist: 'Nghệ sĩ',
  durationSec: 200,
  artwork: 'https://img/480.jpg',
  artworkSmall: null,
  genre: null,
  pageUrl: null,
  license: null,
  canDownload: false,
  plays: null,
  ...patch,
});
const queue = [track(1), track(2), track(3)];
const lastUri = () => mockEngine.replace.mock.calls.at(-1)![0].uri as string;

beforeEach(() => {
  jest.useFakeTimers();
  useLibrary.setState({ saved: {}, recent: [], searches: [] });
  usePlayer.setState({ queue: [], index: 0, current: null, status: 'idle', position: 0, duration: 0, error: null, repeat: 'off' });
});

afterEach(() => {
  jest.useRealTimers();
});

describe('trình phát', () => {
  it('phát trực tuyến bài chưa lưu và báo cho màn hình khoá', () => {
    usePlayer.getState().playQueue(queue, 1);
    expect(lastUri()).toBe('https://api.audius.co/v1/tracks/t2/stream?app_name=DuAm');
    expect(mockEngine.play).toHaveBeenCalledTimes(1);
    expect(mockEngine.setActiveForLockScreen).toHaveBeenCalledWith(
      true,
      expect.objectContaining({ title: 'Bài 2', artist: 'Nghệ sĩ' }),
      expect.anything(),
    );
    expect(usePlayer.getState()).toMatchObject({ index: 1, status: 'loading', duration: 200 });
    expect(useLibrary.getState().recent[0].key).toBe('audius:t2');
  });

  it('bài đã lưu thì phát từ tệp trong máy', () => {
    useLibrary.getState().addSaved({ track: queue[0], relPath: 'music/a/1.mp3', bytes: 1, savedAt: 1 });
    usePlayer.getState().playQueue(queue, 0);
    expect(lastUri()).toBe('file:///docs/music/a/1.mp3');
  });

  it('cập nhật vị trí và trạng thái theo tín hiệu của máy phát', () => {
    usePlayer.getState().playQueue(queue, 0);
    emit({ playing: true, currentTime: 12.5, duration: 201 });
    expect(usePlayer.getState()).toMatchObject({ status: 'playing', position: 12.5, duration: 201 });

    usePlayer.getState().toggle();
    expect(mockEngine.pause).toHaveBeenCalled();
    expect(usePlayer.getState().status).toBe('paused');
    emit({ playing: false, currentTime: 12.5, duration: 201 });
    expect(usePlayer.getState().status).toBe('paused');

    usePlayer.getState().toggle();
    expect(usePlayer.getState().status).toBe('loading');
  });

  it('hết bài thì tự sang bài kế, hết danh sách thì dừng', () => {
    usePlayer.getState().playQueue(queue, 1);
    emit({ didJustFinish: true });
    expect(usePlayer.getState().index).toBe(2);
    emit({ didJustFinish: true });
    expect(usePlayer.getState()).toMatchObject({ index: 2, status: 'paused', position: 0 });
    expect(mockEngine.replace).toHaveBeenCalledTimes(2);
  });

  it('tín hiệu "hết bài" lặp lại không làm nhảy hai bài', () => {
    usePlayer.getState().playQueue(queue, 0);
    emit({ didJustFinish: true });
    expect(usePlayer.getState().index).toBe(1);
    emit({ playing: true, currentTime: 1, duration: 200 });
    expect(usePlayer.getState().index).toBe(1);
  });

  it('lặp một bài và lặp cả danh sách', () => {
    usePlayer.getState().playQueue(queue, 2);
    usePlayer.getState().cycleRepeat();
    expect(usePlayer.getState().repeat).toBe('all');
    emit({ didJustFinish: true });
    expect(usePlayer.getState().index).toBe(0);

    usePlayer.getState().cycleRepeat();
    expect(usePlayer.getState().repeat).toBe('one');
    emit({ didJustFinish: true });
    expect(usePlayer.getState().index).toBe(0);
    expect(mockEngine.replace).toHaveBeenCalledTimes(3);
  });

  it('nút bài sau quay vòng; nút bài trước tua về đầu nếu đã nghe quá 3 giây', () => {
    usePlayer.getState().playQueue(queue, 2);
    usePlayer.getState().next();
    expect(usePlayer.getState().index).toBe(0);

    usePlayer.getState().next();
    emit({ playing: true, currentTime: 40, duration: 200 });
    usePlayer.getState().previous();
    expect(usePlayer.getState().index).toBe(1);
    expect(mockEngine.seekTo).toHaveBeenLastCalledWith(0);

    emit({ playing: true, currentTime: 1, duration: 200 });
    usePlayer.getState().previous();
    expect(usePlayer.getState().index).toBe(0);
  });

  it('tua không vượt quá cuối bài', () => {
    usePlayer.getState().playQueue(queue, 0);
    emit({ playing: true, currentTime: 5, duration: 200 });
    usePlayer.getState().seekTo(999);
    expect(mockEngine.seekTo).toHaveBeenLastCalledWith(199.5);
    usePlayer.getState().seekTo(-5);
    expect(mockEngine.seekTo).toHaveBeenLastCalledWith(0);
  });

  it('lỗi phát hiện ra thông báo và bấm phát lại là nạp lại bài', () => {
    usePlayer.getState().playQueue(queue, 0);
    emit({ error: 'decode' });
    expect(usePlayer.getState().status).toBe('error');
    expect(usePlayer.getState().error).toMatch(/Không phát được/);
    usePlayer.getState().toggle();
    expect(mockEngine.replace).toHaveBeenCalledTimes(2);
    expect(usePlayer.getState()).toMatchObject({ status: 'loading', error: null });
  });

  it('mạng quá chậm thì sau 25 giây báo lỗi thay vì quay mãi', () => {
    usePlayer.getState().playQueue(queue, 0);
    jest.advanceTimersByTime(24000);
    expect(usePlayer.getState().status).toBe('loading');
    jest.advanceTimersByTime(1500);
    expect(usePlayer.getState().status).toBe('error');
    expect(usePlayer.getState().error).toMatch(/Mạng quá chậm/);
  });

  it('tệp trong máy không còn nguồn phát thì báo lỗi rõ ràng', () => {
    const local = track(9, { key: 'local:x', source: 'local', id: 'x' });
    usePlayer.getState().playQueue([local], 0);
    expect(mockEngine.replace).not.toHaveBeenCalled();
    expect(usePlayer.getState()).toMatchObject({ status: 'error', current: local });
  });
});
