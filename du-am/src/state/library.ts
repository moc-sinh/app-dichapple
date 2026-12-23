import AsyncStorage from '@react-native-async-storage/async-storage';
import { create } from 'zustand';
import { createJSONStorage, persist } from 'zustand/middleware';

import type { Track } from '@/music/types';

import { fileExists, importAudioFiles, removeStored } from './files';

export type SavedTrack = { track: Track; relPath: string; bytes: number; savedAt: number };

type LibraryState = {
  saved: Record<string, SavedTrack>;
  recent: Track[];
  searches: string[];
  hydrated: boolean;
  addSaved: (entry: SavedTrack) => void;
  removeSaved: (key: string) => void;
  removeAllSaved: () => void;
  addRecent: (track: Track) => void;
  addSearch: (query: string) => void;
  clearSearches: () => void;
  importFromDevice: () => Promise<number>;
};

const RECENT_MAX = 20;
const SEARCH_MAX = 8;

export const useLibrary = create<LibraryState>()(
  persist(
    (set, get) => ({
      saved: {},
      recent: [],
      searches: [],
      hydrated: false,
      addSaved: (entry) => set((s) => ({ saved: { ...s.saved, [entry.track.key]: entry } })),
      removeSaved: (key) => {
        const entry = get().saved[key];
        if (!entry) return;
        try {
          removeStored(entry.relPath);
        } catch {
          // Tệp đã không còn thì chỉ cần bỏ khỏi danh sách.
        }
        set((s) => {
          const { [key]: _gone, ...rest } = s.saved;
          return { saved: rest };
        });
      },
      removeAllSaved: () => {
        for (const key of Object.keys(get().saved)) get().removeSaved(key);
      },
      addRecent: (track) =>
        set((s) => ({ recent: [track, ...s.recent.filter((t) => t.key !== track.key)].slice(0, RECENT_MAX) })),
      addSearch: (query) => {
        const q = query.trim();
        if (!q) return;
        set((s) => ({
          searches: [q, ...s.searches.filter((x) => x.toLowerCase() !== q.toLowerCase())].slice(0, SEARCH_MAX),
        }));
      },
      clearSearches: () => set({ searches: [] }),
      importFromDevice: async () => {
        const files = await importAudioFiles();
        const now = Date.now();
        files.forEach((f, i) => {
          const key = `local:${f.relPath}`;
          get().addSaved({
            relPath: f.relPath,
            bytes: f.bytes,
            savedAt: now + i,
            track: {
              key,
              source: 'local',
              id: f.relPath,
              title: f.name.replace(/\.[a-z0-9]{2,5}$/i, '').replace(/[_]+/g, ' ').trim() || f.name,
              artist: 'Tệp trong máy',
              durationSec: null,
              artwork: null,
              artworkSmall: null,
              genre: null,
              pageUrl: null,
              license: null,
              canDownload: false,
              plays: null,
            },
          });
        });
        return files.length;
      },
    }),
    {
      name: 'du-am.library.v1',
      storage: createJSONStorage(() => AsyncStorage),
      partialize: (s) => ({ saved: s.saved, recent: s.recent, searches: s.searches }),
      onRehydrateStorage: () => (state) => {
        if (!state) return;
        // Bỏ các mục mà tệp không còn (người dùng xoá dữ liệu ứng dụng, cài lại, ...).
        const kept: Record<string, SavedTrack> = {};
        for (const [key, entry] of Object.entries(state.saved ?? {})) {
          if (fileExists(entry.relPath)) kept[key] = entry;
        }
        useLibrary.setState({ saved: kept, hydrated: true });
      },
    },
  ),
);

/** Danh sách đã lưu, mới nhất trước. */
export function savedList(saved: Record<string, SavedTrack>): SavedTrack[] {
  return Object.values(saved).sort((a, b) => b.savedAt - a.savedAt);
}

export function savedBytes(saved: Record<string, SavedTrack>): number {
  return Object.values(saved).reduce((sum, e) => sum + (e.bytes || 0), 0);
}
