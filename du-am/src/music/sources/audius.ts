import { getJson } from '../http';
import type { Page, Track } from '../types';

const BASE = 'https://api.audius.co/v1';
const APP = 'app_name=DuAm';
const PAGE_SIZE = 20;

/** Chỉ các trường ứng dụng dùng. Tên trường đúng như API Audius trả về. */
export type AudiusTrack = {
  id: string;
  title: string;
  duration: number;
  genre?: string | null;
  permalink?: string | null;
  license?: string | null;
  play_count?: number | null;
  artwork?: Record<string, string> | null;
  user: { name: string; handle: string };
  is_streamable?: boolean;
  is_stream_gated?: boolean;
  is_downloadable?: boolean;
  is_download_gated?: boolean;
  is_delete?: boolean;
  is_unlisted?: boolean;
  is_available?: boolean;
  access?: { stream?: boolean; download?: boolean } | null;
};

/** Bài nghe được công khai: bỏ bài đã xoá, bài ẩn và bài phải trả tiền mới nghe. */
export function isPlayable(t: AudiusTrack): boolean {
  return (
    t.is_streamable !== false &&
    !t.is_stream_gated &&
    !t.is_delete &&
    !t.is_unlisted &&
    t.is_available !== false &&
    t.access?.stream !== false
  );
}

export function mapAudiusTrack(t: AudiusTrack): Track {
  const license = t.license && !/all rights reserved/i.test(t.license) ? t.license.replace(/^.*?(CC .+)$/, '$1') : null;
  return {
    key: `audius:${t.id}`,
    source: 'audius',
    id: t.id,
    title: t.title.trim() || 'Không tên',
    artist: t.user?.name?.trim() || t.user?.handle || 'Không rõ nghệ sĩ',
    durationSec: Number.isFinite(t.duration) ? t.duration : null,
    artwork: t.artwork?.['480x480'] ?? t.artwork?.['1000x1000'] ?? null,
    artworkSmall: t.artwork?.['150x150'] ?? t.artwork?.['480x480'] ?? null,
    genre: t.genre ?? null,
    pageUrl: t.permalink ? `https://audius.co${t.permalink}` : null,
    license,
    canDownload: !!t.is_downloadable && !t.is_download_gated && t.access?.download !== false,
    plays: t.play_count ?? null,
  };
}

type ListResponse = { data?: AudiusTrack[] };

function toTracks(res: ListResponse): Track[] {
  return (res.data ?? []).filter(isPlayable).map(mapAudiusTrack);
}

export async function audiusTrending(genre?: string, signal?: AbortSignal): Promise<Track[]> {
  const g = genre ? `&genre=${encodeURIComponent(genre)}` : '';
  return toTracks(await getJson<ListResponse>(`${BASE}/tracks/trending?time=week&limit=30${g}&${APP}`, signal));
}

const FILTER_BATCH = 50;
const FILTER_MAX_BATCHES = 3;

/**
 * `cursor` là vị trí bắt đầu (offset); trang đầu truyền 0, các trang sau truyền lại `next`.
 *
 * Khi chỉ lấy bài tải được: tham số `is_downloadable` của Audius trả cả những bài
 * "tải có điều kiện" (phải theo dõi nghệ sĩ hoặc trả tiền). Ứng dụng không mở được
 * các bài đó, nên lọc lại theo `canDownload` và lấy thêm cho tới khi đủ một trang.
 */
export async function audiusSearch(
  query: string,
  cursor: number,
  opts: { downloadableOnly?: boolean } = {},
  signal?: AbortSignal,
): Promise<Page<Track>> {
  const base = `${BASE}/tracks/search?query=${encodeURIComponent(query)}&${APP}`;
  if (!opts.downloadableOnly) {
    const raw = (await getJson<ListResponse>(`${base}&limit=${PAGE_SIZE}&offset=${cursor}`, signal)).data ?? [];
    return { items: raw.filter(isPlayable).map(mapAudiusTrack), next: raw.length === PAGE_SIZE ? cursor + PAGE_SIZE : null };
  }
  const items: Track[] = [];
  let offset = cursor;
  for (let batch = 0; batch < FILTER_MAX_BATCHES; batch++) {
    const url = `${base}&is_downloadable=true&limit=${FILTER_BATCH}&offset=${offset}`;
    const raw = (await getJson<ListResponse>(url, signal)).data ?? [];
    offset += raw.length;
    items.push(...raw.filter(isPlayable).map(mapAudiusTrack).filter((t) => t.canDownload));
    if (raw.length < FILTER_BATCH) return { items, next: null };
    if (items.length >= PAGE_SIZE / 2) break;
  }
  return { items, next: offset };
}

/** Trình phát tự đi theo chuyển hướng 302 tới máy chủ nội dung. */
export function audiusStreamUrl(id: string): string {
  return `${BASE}/tracks/${encodeURIComponent(id)}/stream?${APP}`;
}

/** Chỉ dùng cho bài có `canDownload`; bài khác máy chủ trả 404. */
export function audiusDownloadUrl(id: string): string {
  return `${BASE}/tracks/${encodeURIComponent(id)}/download?${APP}`;
}

/** Thể loại theo đúng tên Audius, kèm nhãn tiếng Việt. */
export const GENRES: { id: string; label: string }[] = [
  { id: 'Lo-Fi', label: 'Lo-fi' },
  { id: 'Ambient', label: 'Thư giãn' },
  { id: 'Acoustic', label: 'Mộc' },
  { id: 'Pop', label: 'Pop' },
  { id: 'Hip-Hop/Rap', label: 'Rap & Hip-hop' },
  { id: 'Electronic', label: 'Điện tử' },
  { id: 'R&B/Soul', label: 'R&B & Soul' },
  { id: 'Jazz', label: 'Jazz' },
  { id: 'Classical', label: 'Cổ điển' },
  { id: 'Rock', label: 'Rock' },
  { id: 'House', label: 'House' },
  { id: 'World', label: 'Nhạc thế giới' },
];
