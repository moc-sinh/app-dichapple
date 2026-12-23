import { createAudioPlayer, setAudioModeAsync, type AudioPlayer, type AudioStatus } from 'expo-audio';
import { create } from 'zustand';

import { streamUrlFor } from '@/music/resolve';
import type { Track } from '@/music/types';

import { uriFor } from './files';
import { useLibrary } from './library';

export type PlayStatus = 'idle' | 'loading' | 'playing' | 'paused' | 'error';
export type RepeatMode = 'off' | 'all' | 'one';

type PlayerState = {
  queue: Track[];
  index: number;
  current: Track | null;
  status: PlayStatus;
  position: number;
  duration: number;
  error: string | null;
  repeat: RepeatMode;
  playQueue: (tracks: Track[], startIndex?: number) => void;
  toggle: () => void;
  next: () => void;
  previous: () => void;
  seekTo: (seconds: number) => void;
  cycleRepeat: () => void;
};

let engine: AudioPlayer | null = null;
/** Người dùng đang muốn nghe (đã bấm phát, chưa bấm dừng). */
let wantsToPlay = false;
/** Tăng mỗi lần nạp bài mới, để bỏ qua tín hiệu đến muộn của bài cũ. */
let loadToken = 0;
let finishedToken = -1;
let watchdog: ReturnType<typeof setTimeout> | null = null;

const LOAD_TIMEOUT_MS = 25000;

function getEngine(): AudioPlayer {
  if (engine) return engine;
  setAudioModeAsync({ playsInSilentMode: true, shouldPlayInBackground: true, interruptionMode: 'doNotMix' }).catch(
    () => undefined,
  );
  engine = createAudioPlayer(null, { updateInterval: 500 });
  engine.addListener('playbackStatusUpdate', onStatus);
  return engine;
}

function clearWatchdog() {
  if (watchdog) clearTimeout(watchdog);
  watchdog = null;
}

function fail(message: string) {
  clearWatchdog();
  wantsToPlay = false;
  usePlayer.setState({ status: 'error', error: message });
}

function onStatus(s: AudioStatus) {
  const state = usePlayer.getState();
  if (!state.current) return;

  if (s.error) {
    fail('Không phát được bài này. Thử bài khác hoặc kiểm tra mạng.');
    return;
  }
  if (s.didJustFinish) {
    if (finishedToken !== loadToken) {
      finishedToken = loadToken;
      advance(true);
    }
    return;
  }

  const duration = s.duration > 0 && Number.isFinite(s.duration) ? s.duration : (state.current.durationSec ?? 0);
  let status: PlayStatus = state.status;
  if (s.playing) {
    status = 'playing';
    clearWatchdog();
  } else if (wantsToPlay) {
    status = 'loading';
  } else if (state.status !== 'error') {
    status = 'paused';
  }
  usePlayer.setState({ position: s.currentTime || 0, duration, status });
}

function load(track: Track, index: number) {
  const saved = useLibrary.getState().saved[track.key];
  const uri = saved ? uriFor(saved.relPath) : streamUrlFor(track);
  if (!uri) {
    usePlayer.setState({ current: track, index });
    fail('Không tìm thấy tệp của bài này trong máy.');
    return;
  }
  loadToken += 1;
  wantsToPlay = true;
  usePlayer.setState({
    current: track,
    index,
    status: 'loading',
    position: 0,
    duration: track.durationSec ?? 0,
    error: null,
  });

  const player = getEngine();
  try {
    player.replace({ uri });
    player.play();
    player.setActiveForLockScreen(
      true,
      { title: track.title, artist: track.artist, artworkUrl: track.artwork ?? undefined },
      { showSeekForward: true, showSeekBackward: true },
    );
  } catch {
    fail('Không phát được bài này. Thử bài khác hoặc kiểm tra mạng.');
    return;
  }

  useLibrary.getState().addRecent(track);

  clearWatchdog();
  const token = loadToken;
  watchdog = setTimeout(() => {
    if (token === loadToken && usePlayer.getState().status === 'loading') {
      engine?.pause();
      fail(saved ? 'Không mở được tệp đã lưu.' : 'Mạng quá chậm nên chưa phát được. Thử lại sau.');
    }
  }, LOAD_TIMEOUT_MS);
}

/** Sang bài kế. `auto` là khi bài hiện tại tự hết, lúc đó mới xét chế độ lặp một bài. */
function advance(auto: boolean) {
  const { queue, index, repeat, current } = usePlayer.getState();
  if (!current || queue.length === 0) return;
  if (auto && repeat === 'one') {
    load(current, index);
    return;
  }
  if (index + 1 < queue.length) {
    load(queue[index + 1], index + 1);
  } else if (repeat === 'all' || !auto) {
    load(queue[0], 0);
  } else {
    wantsToPlay = false;
    clearWatchdog();
    usePlayer.setState({ status: 'paused', position: 0 });
    engine?.pause();
    engine?.seekTo(0).catch(() => undefined);
  }
}

export const usePlayer = create<PlayerState>()((set, get) => ({
  queue: [],
  index: 0,
  current: null,
  status: 'idle',
  position: 0,
  duration: 0,
  error: null,
  repeat: 'off',

  playQueue: (tracks, startIndex = 0) => {
    if (tracks.length === 0) return;
    const index = Math.min(Math.max(startIndex, 0), tracks.length - 1);
    set({ queue: tracks });
    load(tracks[index], index);
  },

  toggle: () => {
    const { current, status, index } = get();
    if (!current) return;
    if (status === 'error') {
      load(current, index);
      return;
    }
    const player = getEngine();
    if (status === 'playing' || status === 'loading') {
      wantsToPlay = false;
      clearWatchdog();
      player.pause();
      set({ status: 'paused' });
    } else {
      wantsToPlay = true;
      player.play();
      set({ status: 'loading' });
    }
  },

  next: () => advance(false),

  previous: () => {
    const { queue, index, position, current } = get();
    if (!current) return;
    if (position > 3 || index === 0) {
      get().seekTo(0);
      return;
    }
    load(queue[index - 1], index - 1);
  },

  seekTo: (seconds) => {
    const { duration, current } = get();
    if (!current) return;
    const target = Math.max(0, Math.min(seconds, duration > 0 ? duration - 0.5 : seconds));
    set({ position: target });
    engine?.seekTo(target).catch(() => undefined);
  },

  cycleRepeat: () => set((s) => ({ repeat: s.repeat === 'off' ? 'all' : s.repeat === 'all' ? 'one' : 'off' })),
}));

/** Bài đang phát bị xoá khỏi máy thì lần phát kế dùng lại luồng trực tuyến; không cần làm gì thêm. */
export function isCurrent(key: string): boolean {
  return usePlayer.getState().current?.key === key;
}
