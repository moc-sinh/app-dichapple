import { Platform } from 'react-native';

import { SourceError } from './types';

/** Internet Archive yêu cầu mọi yêu cầu tự động tự giới thiệu. Trình duyệt không cho đặt tiêu đề này. */
export const CLIENT_HEADERS: Record<string, string> =
  Platform.OS === 'web' ? {} : { 'User-Agent': 'DuAm/1.0 (ung dung nghe nhac ca nhan)' };

/** GET JSON với thời hạn chờ và lỗi đã phân loại để giao diện nói đúng chuyện gì xảy ra. */
export async function getJson<T>(url: string, signal?: AbortSignal, timeoutMs = 15000): Promise<T> {
  const controller = new AbortController();
  const timer = setTimeout(() => controller.abort(), timeoutMs);
  const onAbort = () => controller.abort();
  signal?.addEventListener('abort', onAbort);
  try {
    let res: Response;
    try {
      res = await fetch(url, { signal: controller.signal, headers: { Accept: 'application/json', ...CLIENT_HEADERS } });
    } catch (e) {
      if (signal?.aborted) throw e;
      throw new SourceError('Không kết nối được. Kiểm tra mạng rồi thử lại.', 'offline');
    }
    if (res.status === 429) throw new SourceError('Nguồn nhạc đang quá tải. Chờ một lát rồi thử lại.', 'rate');
    if (res.status === 404 || res.status === 410) throw new SourceError('Nội dung này không còn trên nguồn.', 'gone');
    if (!res.ok) throw new SourceError(`Nguồn nhạc trả lỗi ${res.status}. Thử lại sau.`, 'server');
    try {
      return (await res.json()) as T;
    } catch {
      throw new SourceError('Nguồn nhạc trả về dữ liệu không đọc được.', 'server');
    }
  } finally {
    clearTimeout(timer);
    signal?.removeEventListener('abort', onAbort);
  }
}

/** `http://creativecommons.org/licenses/by-nc-sa/4.0/` → `CC BY-NC-SA 4.0` */
export function licenseLabel(url: string | null | undefined): string | null {
  if (!url) return null;
  const cc = /creativecommons\.org\/licenses\/([a-z-]+)\/(\d(?:\.\d)?)/i.exec(url);
  if (cc) return `CC ${cc[1].toUpperCase()} ${cc[2]}`;
  if (/creativecommons\.org\/publicdomain\/zero/i.test(url)) return 'CC0 (phạm vi công cộng)';
  if (/creativecommons\.org\/publicdomain\/mark/i.test(url)) return 'Phạm vi công cộng';
  return null;
}
