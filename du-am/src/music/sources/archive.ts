import { getJson, licenseLabel } from '../http';
import type { Album, Page, Track } from '../types';

/**
 * Chỉ tìm trong bộ sưu tập "netlabels" của Internet Archive và chỉ lấy mục có khai báo
 * giấy phép Creative Commons: nhạc do các hãng đĩa mạng phát hành để mọi người nghe,
 * tải và chia sẻ kèm ghi công. Internet Archive không tự cấp phép; quyền dùng đến từ
 * giấy phép của từng album, nên ứng dụng luôn hiện giấy phép và dẫn về trang gốc.
 */
const SCOPE = 'collection:netlabels AND mediatype:audio AND licenseurl:*creativecommons*';
const ROWS = 20;

type SearchDoc = { identifier: string; title?: string; creator?: string | string[]; licenseurl?: string };
type SearchResponse = { response?: { numFound: number; docs: SearchDoc[] } };

export type ArchiveFile = {
  name: string;
  format?: string;
  length?: string;
  title?: string;
  artist?: string;
  creator?: string;
  track?: string;
};
export type ArchiveMetadata = {
  metadata?: { title?: string; creator?: string | string[]; licenseurl?: string };
  files?: ArchiveFile[];
};

const first = (v: string | string[] | undefined): string | undefined => (Array.isArray(v) ? v[0] : v);

export function mapArchiveAlbum(d: SearchDoc): Album {
  return {
    key: `archive:${d.identifier}`,
    source: 'archive',
    id: d.identifier,
    title: cleanAlbumTitle(d.title ?? d.identifier, first(d.creator)),
    artist: first(d.creator)?.trim() || 'Nhiều nghệ sĩ',
    artwork: `https://archive.org/services/img/${encodeURIComponent(d.identifier)}`,
    pageUrl: `https://archive.org/details/${encodeURIComponent(d.identifier)}`,
    license: licenseLabel(d.licenseurl),
  };
}

/**
 * Tên album trên Archive thường kèm mã phát hành và lặp lại tên nghệ sĩ:
 * `[109] Mi Cosa - Music from Airports` → `Music from Airports`.
 */
export function cleanAlbumTitle(title: string, creator?: string): string {
  let t = title
    .replace(/^\s*[[(][^\])]{1,24}[\])]\s*/, '')
    .replace(/\s*[[(][^\])]*\d[^\])]*[\])]\s*$/, '')
    .trim();
  const artist = creator?.trim();
  if (artist && t.toLowerCase().startsWith(`${artist.toLowerCase()} - `)) t = t.slice(artist.length + 3).trim();
  return t || title.trim();
}

/** `284.95` hoặc `4:44` hoặc `1:02:03` → giây. */
export function parseLength(length: string | undefined): number | null {
  if (!length) return null;
  if (/^\d+(\.\d+)?$/.test(length)) return Math.round(parseFloat(length));
  const parts = length.split(':').map(Number);
  if (parts.some((n) => !Number.isFinite(n))) return null;
  return Math.round(parts.reduce((acc, n) => acc * 60 + n, 0));
}

export function archiveFileUrl(identifier: string, name: string): string {
  const path = name.split('/').map(encodeURIComponent).join('/');
  return `https://archive.org/download/${encodeURIComponent(identifier)}/${path}`;
}

const MP3_FORMATS = ['VBR MP3', '320Kbps MP3', '256Kbps MP3', '192Kbps MP3', '128Kbps MP3', 'MP3', '64Kbps MP3'];

/** Chọn mỗi bài một tệp MP3 (ưu tiên bản gốc VBR), xếp theo số thứ tự bài. */
export function mapArchiveTracks(album: Album, meta: ArchiveMetadata): Track[] {
  const files = (meta.files ?? []).filter((f) => f.format && MP3_FORMATS.includes(f.format));
  const bestFormat = MP3_FORMATS.find((fmt) => files.some((f) => f.format === fmt));
  const chosen = files.filter((f) => f.format === bestFormat);
  const order = (f: ArchiveFile) => parseInt(f.track ?? '', 10) || Number.MAX_SAFE_INTEGER;
  chosen.sort((a, b) => order(a) - order(b) || a.name.localeCompare(b.name));
  const albumArtist = first(meta.metadata?.creator)?.trim() || album.artist;
  const license = licenseLabel(meta.metadata?.licenseurl) ?? album.license;
  return chosen.map((f) => ({
    key: `archive:${album.id}/${f.name}`,
    source: 'archive' as const,
    id: `${album.id}/${f.name}`,
    title: f.title?.trim() || f.name.replace(/^.*\//, '').replace(/\.mp3$/i, '').replace(/[_]+/g, ' '),
    artist: f.artist?.trim() || f.creator?.trim() || albumArtist,
    durationSec: parseLength(f.length),
    artwork: album.artwork,
    artworkSmall: album.artwork,
    genre: null,
    pageUrl: album.pageUrl,
    license,
    canDownload: true,
    plays: null,
  }));
}

async function search(q: string, sort: string, page: number, signal?: AbortSignal): Promise<Page<Album>> {
  const params = [
    `q=${encodeURIComponent(q)}`,
    ...['identifier', 'title', 'creator', 'licenseurl'].map((f) => `fl%5B%5D=${f}`),
    `sort%5B%5D=${encodeURIComponent(sort)}`,
    `rows=${ROWS}`,
    `page=${page + 1}`,
    'output=json',
  ].join('&');
  const res = await getJson<SearchResponse>(`https://archive.org/advancedsearch.php?${params}`, signal, 20000);
  const docs = res.response?.docs ?? [];
  const total = res.response?.numFound ?? 0;
  return { items: docs.map(mapArchiveAlbum), next: (page + 1) * ROWS < total ? page + 1 : null };
}

/** Bỏ ký tự có nghĩa riêng trong cú pháp tìm kiếm của Archive để người dùng gõ gì cũng an toàn. */
export function escapeQuery(input: string): string {
  return input.replace(/[+\-&|!(){}[\]^"~*?:\\/]/g, ' ').replace(/\s+/g, ' ').trim();
}

export function archiveSearch(query: string, page: number, signal?: AbortSignal): Promise<Page<Album>> {
  const q = escapeQuery(query);
  return search(q ? `(${q}) AND ${SCOPE}` : SCOPE, 'downloads desc', page, signal);
}

export function archivePopular(signal?: AbortSignal): Promise<Page<Album>> {
  return search(SCOPE, 'week desc', 0, signal);
}

export async function archiveAlbumTracks(album: Album, signal?: AbortSignal): Promise<Track[]> {
  const meta = await getJson<ArchiveMetadata>(`https://archive.org/metadata/${encodeURIComponent(album.id)}`, signal, 20000);
  return mapArchiveTracks(album, meta);
}

/** Tệp của Archive vừa là luồng nghe vừa là tệp tải. */
export function archiveTrackUrl(trackId: string): string {
  const slash = trackId.indexOf('/');
  return archiveFileUrl(trackId.slice(0, slash), trackId.slice(slash + 1));
}
