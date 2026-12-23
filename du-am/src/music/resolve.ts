import { archiveTrackUrl } from './sources/archive';
import { audiusDownloadUrl, audiusStreamUrl } from './sources/audius';
import type { Track } from './types';

/** Địa chỉ nghe trực tuyến của một bài. Bài đã lưu thì trình phát dùng tệp trong máy thay cho địa chỉ này. */
export function streamUrlFor(track: Track): string | null {
  if (track.source === 'audius') return audiusStreamUrl(track.id);
  if (track.source === 'archive') return archiveTrackUrl(track.id);
  return null;
}

/** Địa chỉ tải về. Trả null khi nguồn hoặc nghệ sĩ không cho tải. */
export function downloadUrlFor(track: Track): string | null {
  if (!track.canDownload) return null;
  if (track.source === 'audius') return audiusDownloadUrl(track.id);
  if (track.source === 'archive') return archiveTrackUrl(track.id);
  return null;
}
