import { audiusDownloadUrl, audiusSearch, audiusStreamUrl, isPlayable, mapAudiusTrack, type AudiusTrack } from '@/music/sources/audius';

const base: AudiusTrack = {
  id: 'D7KyD',
  title: '  Mưa trên phố  ',
  duration: 201,
  genre: 'Lo-Fi',
  permalink: '/nghe-si/mua-tren-pho',
  license: 'Attribution CC BY',
  play_count: 12,
  artwork: { '150x150': 'https://img/150.jpg', '480x480': 'https://img/480.jpg', '1000x1000': 'https://img/1000.jpg' },
  user: { name: 'Nghệ Sĩ', handle: 'nghe-si' },
  is_streamable: true,
  is_downloadable: true,
  is_download_gated: false,
  access: { stream: true, download: true },
};

describe('mapAudiusTrack', () => {
  it('giữ đúng thông tin bài và nghệ sĩ', () => {
    const t = mapAudiusTrack(base);
    expect(t).toMatchObject({
      key: 'audius:D7KyD',
      source: 'audius',
      title: 'Mưa trên phố',
      artist: 'Nghệ Sĩ',
      durationSec: 201,
      artwork: 'https://img/480.jpg',
      artworkSmall: 'https://img/150.jpg',
      pageUrl: 'https://audius.co/nghe-si/mua-tren-pho',
      license: 'CC BY',
      canDownload: true,
    });
  });

  it('chỉ cho tải khi nghệ sĩ bật tải và không kèm điều kiện', () => {
    expect(mapAudiusTrack({ ...base, is_downloadable: false }).canDownload).toBe(false);
    expect(mapAudiusTrack({ ...base, is_download_gated: true }).canDownload).toBe(false);
    expect(mapAudiusTrack({ ...base, access: { stream: true, download: false } }).canDownload).toBe(false);
    expect(mapAudiusTrack({ ...base, is_downloadable: undefined }).canDownload).toBe(false);
  });

  it('không gắn nhãn giấy phép cho bài giữ toàn quyền', () => {
    expect(mapAudiusTrack({ ...base, license: 'All rights reserved' }).license).toBeNull();
    expect(mapAudiusTrack({ ...base, license: null }).license).toBeNull();
  });

  it('có tên thay thế khi dữ liệu thiếu', () => {
    const t = mapAudiusTrack({ ...base, title: '   ', user: { name: '', handle: 'tay-choi' }, artwork: null, permalink: null });
    expect(t.title).toBe('Không tên');
    expect(t.artist).toBe('tay-choi');
    expect(t.artwork).toBeNull();
    expect(t.pageUrl).toBeNull();
  });
});

describe('isPlayable', () => {
  it('nhận bài công khai', () => {
    expect(isPlayable(base)).toBe(true);
  });
  it('bỏ bài đã xoá, ẩn, phải trả tiền hoặc không còn', () => {
    expect(isPlayable({ ...base, is_delete: true })).toBe(false);
    expect(isPlayable({ ...base, is_unlisted: true })).toBe(false);
    expect(isPlayable({ ...base, is_stream_gated: true })).toBe(false);
    expect(isPlayable({ ...base, is_available: false })).toBe(false);
    expect(isPlayable({ ...base, is_streamable: false })).toBe(false);
    expect(isPlayable({ ...base, access: { stream: false } })).toBe(false);
  });
});

describe('địa chỉ Audius', () => {
  it('trỏ đúng điểm cuối nghe và tải', () => {
    expect(audiusStreamUrl('D7KyD')).toBe('https://api.audius.co/v1/tracks/D7KyD/stream?app_name=DuAm');
    expect(audiusDownloadUrl('D7KyD')).toBe('https://api.audius.co/v1/tracks/D7KyD/download?app_name=DuAm');
  });
});

describe('audiusSearch', () => {
  const realFetch = globalThis.fetch;
  afterEach(() => {
    globalThis.fetch = realFetch;
  });

  const respond = (data: AudiusTrack[]) => ({ ok: true, status: 200, json: async () => ({ data }) }) as unknown as Response;
  const many = (n: number, patch: (i: number) => Partial<AudiusTrack>) =>
    Array.from({ length: n }, (_, i) => ({ ...base, id: `t${i}`, ...patch(i) }));

  it('tìm thường: một lượt gọi, con trỏ là vị trí kế tiếp', async () => {
    const fetchMock = jest.fn().mockResolvedValue(respond(many(20, () => ({}))));
    globalThis.fetch = fetchMock as unknown as typeof fetch;
    const page = await audiusSearch('mưa', 0);
    expect(fetchMock).toHaveBeenCalledTimes(1);
    const url = String(fetchMock.mock.calls[0][0]);
    expect(url).toContain('query=m%C6%B0a');
    expect(url).toContain('offset=0');
    expect(url).not.toContain('is_downloadable');
    expect(page.items).toHaveLength(20);
    expect(page.next).toBe(20);
  });

  it('hết kết quả thì không còn trang kế', async () => {
    globalThis.fetch = jest.fn().mockResolvedValue(respond(many(7, () => ({})))) as unknown as typeof fetch;
    const page = await audiusSearch('mưa', 40);
    expect(page.items).toHaveLength(7);
    expect(page.next).toBeNull();
  });

  it('lọc bài tải được: bỏ bài tải có điều kiện và lấy thêm cho đủ trang', async () => {
    // Lượt 1: 50 bài nhưng chỉ 4 bài tải tự do. Lượt 2: 50 bài, 10 bài tải tự do.
    const first = many(50, (i) => ({ id: `a${i}`, is_download_gated: i >= 4, access: { stream: true, download: i < 4 } }));
    const second = many(50, (i) => ({ id: `b${i}`, is_download_gated: i >= 10 }));
    const fetchMock = jest.fn().mockResolvedValueOnce(respond(first)).mockResolvedValueOnce(respond(second));
    globalThis.fetch = fetchMock as unknown as typeof fetch;

    const page = await audiusSearch('piano', 0, { downloadableOnly: true });

    expect(fetchMock).toHaveBeenCalledTimes(2);
    expect(String(fetchMock.mock.calls[0][0])).toContain('is_downloadable=true');
    expect(String(fetchMock.mock.calls[1][0])).toContain('offset=50');
    expect(page.items).toHaveLength(14);
    expect(page.items.every((t) => t.canDownload)).toBe(true);
    expect(page.next).toBe(100);
  });

  it('lọc bài tải được: dừng khi nguồn hết bài', async () => {
    const only = many(12, (i) => ({ id: `c${i}`, is_download_gated: i % 2 === 0 }));
    const fetchMock = jest.fn().mockResolvedValueOnce(respond(only));
    globalThis.fetch = fetchMock as unknown as typeof fetch;
    const page = await audiusSearch('hiếm', 0, { downloadableOnly: true });
    expect(fetchMock).toHaveBeenCalledTimes(1);
    expect(page.items).toHaveLength(6);
    expect(page.next).toBeNull();
  });

  it('báo lỗi dễ hiểu khi mất mạng hoặc nguồn quá tải', async () => {
    globalThis.fetch = jest.fn().mockRejectedValue(new TypeError('Network request failed')) as unknown as typeof fetch;
    await expect(audiusSearch('x', 0)).rejects.toMatchObject({ name: 'SourceError', kind: 'offline' });
    globalThis.fetch = jest.fn().mockResolvedValue({ ok: false, status: 429 }) as unknown as typeof fetch;
    await expect(audiusSearch('x', 0)).rejects.toMatchObject({ name: 'SourceError', kind: 'rate' });
  });
});
