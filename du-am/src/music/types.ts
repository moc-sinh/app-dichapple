export type SourceId = 'audius' | 'archive' | 'local';

export type Track = {
  /** Khoá duy nhất trong toàn ứng dụng, ví dụ `audius:Zp6ZvE7`. */
  key: string;
  source: SourceId;
  /** Mã trong nguồn. Với Internet Archive là `mã-album/tên-tệp`. */
  id: string;
  title: string;
  artist: string;
  durationSec: number | null;
  artwork: string | null;
  artworkSmall: string | null;
  genre: string | null;
  /** Trang gốc của bài, dùng để ghi nguồn và dẫn về. */
  pageUrl: string | null;
  /** Nhãn giấy phép dễ đọc, ví dụ `CC BY-NC-SA 4.0`. */
  license: string | null;
  /** Nguồn và nghệ sĩ có cho phép lưu về máy hay không. */
  canDownload: boolean;
  plays: number | null;
};

export type Album = {
  key: string;
  source: 'archive';
  id: string;
  title: string;
  artist: string;
  artwork: string | null;
  pageUrl: string;
  license: string | null;
};

export type Page<T> = { items: T[]; next: number | null };

export const SOURCE_NAMES: Record<SourceId, string> = {
  audius: 'Audius',
  archive: 'Internet Archive',
  local: 'Tệp trong máy',
};

export class SourceError extends Error {
  constructor(
    message: string,
    readonly kind: 'offline' | 'rate' | 'server' | 'gone',
  ) {
    super(message);
    this.name = 'SourceError';
  }
}
