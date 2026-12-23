import { explainLicense } from '@/music/license';
import { licenseLabel } from '@/music/http';
import {
  archiveFileUrl,
  archiveTrackUrl,
  cleanAlbumTitle,
  escapeQuery,
  mapArchiveAlbum,
  mapArchiveTracks,
  parseLength,
} from '@/music/sources/archive';

describe('cleanAlbumTitle', () => {
  it('bỏ mã phát hành ở đầu và cuối', () => {
    expect(cleanAlbumTitle('[109] Music from Airports')).toBe('Music from Airports');
    expect(cleanAlbumTitle('(o2label 04-011) Night Drive')).toBe('Night Drive');
    expect(cleanAlbumTitle('Sententia [USC-WR-1203.0033]')).toBe('Sententia');
  });
  it('bỏ tên nghệ sĩ lặp lại ở đầu', () => {
    expect(cleanAlbumTitle('AlmA - Sententia [USC-WR-1203.0033]', 'AlmA')).toBe('Sententia');
    expect(cleanAlbumTitle('alma - Sententia', 'AlmA')).toBe('Sententia');
  });
  it('giữ nguyên tên bình thường, kể cả ngoặc không phải mã', () => {
    expect(cleanAlbumTitle('Another Day, Another Way')).toBe('Another Day, Another Way');
    expect(cleanAlbumTitle('Songs (Deluxe)')).toBe('Songs (Deluxe)');
  });
  it('không bao giờ trả về chuỗi rỗng', () => {
    expect(cleanAlbumTitle('[2010]')).toBe('[2010]');
  });
});

describe('parseLength', () => {
  it('đọc giây và dạng đồng hồ', () => {
    expect(parseLength('284.95')).toBe(285);
    expect(parseLength('4:44')).toBe(284);
    expect(parseLength('1:02:03')).toBe(3723);
  });
  it('trả null khi không đọc được', () => {
    expect(parseLength(undefined)).toBeNull();
    expect(parseLength('')).toBeNull();
    expect(parseLength('abc')).toBeNull();
  });
});

describe('escapeQuery', () => {
  it('bỏ ký tự điều khiển của cú pháp tìm kiếm', () => {
    expect(escapeQuery('rock AND (title:"x") *')).toBe('rock AND title x');
    expect(escapeQuery('  nhạc   không lời  ')).toBe('nhạc không lời');
    expect(escapeQuery('a/b\\c')).toBe('a b c');
  });
});

describe('địa chỉ tệp Archive', () => {
  it('mã hoá từng đoạn đường dẫn nhưng giữ dấu gạch chéo', () => {
    expect(archiveFileUrl('my album', 'disc 1/01 Bài hát.mp3')).toBe(
      'https://archive.org/download/my%20album/disc%201/01%20B%C3%A0i%20h%C3%A1t.mp3',
    );
    expect(archiveTrackUrl('ns050/01-song.mp3')).toBe('https://archive.org/download/ns050/01-song.mp3');
    expect(archiveTrackUrl('ns050/cd1/01 song.mp3')).toBe('https://archive.org/download/ns050/cd1/01%20song.mp3');
  });
});

describe('mapArchiveAlbum', () => {
  it('dựng album kèm bìa, trang gốc và giấy phép', () => {
    const a = mapArchiveAlbum({
      identifier: 'ns050',
      title: '[NS050] Another Day, Another Way',
      creator: ['No-Source Netlabel', 'khác'],
      licenseurl: 'http://creativecommons.org/licenses/by-nc-sa/3.0/',
    });
    expect(a).toEqual({
      key: 'archive:ns050',
      source: 'archive',
      id: 'ns050',
      title: 'Another Day, Another Way',
      artist: 'No-Source Netlabel',
      artwork: 'https://archive.org/services/img/ns050',
      pageUrl: 'https://archive.org/details/ns050',
      license: 'CC BY-NC-SA 3.0',
    });
  });
  it('có tên thay thế khi thiếu tiêu đề và nghệ sĩ', () => {
    const a = mapArchiveAlbum({ identifier: 'x1' });
    expect(a.title).toBe('x1');
    expect(a.artist).toBe('Nhiều nghệ sĩ');
    expect(a.license).toBeNull();
  });
});

describe('mapArchiveTracks', () => {
  const album = mapArchiveAlbum({ identifier: 'ns050', title: 'Album', creator: 'Hãng', licenseurl: 'https://creativecommons.org/licenses/by/4.0/' });

  it('mỗi bài một tệp MP3 tốt nhất, xếp theo số thứ tự', () => {
    const tracks = mapArchiveTracks(album, {
      metadata: { creator: 'Hãng', licenseurl: 'https://creativecommons.org/licenses/by/4.0/' },
      files: [
        { name: '02-b.mp3', format: 'VBR MP3', length: '3:20', title: 'Bài hai', artist: 'B', track: '2' },
        { name: '02-b_64kb.mp3', format: '64Kbps MP3', length: '3:20', title: 'Bài hai', track: '2' },
        { name: '01-a.mp3', format: 'VBR MP3', length: '241.3', title: 'Bài một', creator: 'A', track: '1/10' },
        { name: '01-a.flac', format: 'Flac', length: '241.3', title: 'Bài một', track: '1' },
        { name: '03_khong_ten.mp3', format: 'VBR MP3' },
        { name: 'cover.jpg', format: 'JPEG' },
      ],
    });
    expect(tracks.map((t) => t.id)).toEqual(['ns050/01-a.mp3', 'ns050/02-b.mp3', 'ns050/03_khong_ten.mp3']);
    expect(tracks[0]).toMatchObject({ title: 'Bài một', artist: 'A', durationSec: 241, canDownload: true, license: 'CC BY 4.0', source: 'archive' });
    expect(tracks[1].artist).toBe('B');
    expect(tracks[2]).toMatchObject({ title: '03 khong ten', artist: 'Hãng', durationSec: null });
  });

  it('dùng bản MP3 thấp hơn khi không có bản gốc', () => {
    const tracks = mapArchiveTracks(album, {
      files: [
        { name: 'a_64kb.mp3', format: '64Kbps MP3', track: '1' },
        { name: 'a_128kb.mp3', format: '128Kbps MP3', track: '1' },
      ],
    });
    expect(tracks.map((t) => t.id)).toEqual(['ns050/a_128kb.mp3']);
  });

  it('album không có MP3 thì danh sách rỗng', () => {
    expect(mapArchiveTracks(album, { files: [{ name: 'a.ogg', format: 'Ogg Vorbis' }] })).toEqual([]);
    expect(mapArchiveTracks(album, {})).toEqual([]);
  });
});

describe('giấy phép', () => {
  it('đổi địa chỉ Creative Commons thành nhãn ngắn', () => {
    expect(licenseLabel('http://creativecommons.org/licenses/by-nc-sa/4.0/')).toBe('CC BY-NC-SA 4.0');
    expect(licenseLabel('https://creativecommons.org/licenses/by/3.0/us/')).toBe('CC BY 3.0');
    expect(licenseLabel('https://creativecommons.org/publicdomain/zero/1.0/')).toBe('CC0 (phạm vi công cộng)');
    expect(licenseLabel('https://example.com/license')).toBeNull();
    expect(licenseLabel(undefined)).toBeNull();
  });
  it('giải thích điều kiện bằng tiếng Việt', () => {
    expect(explainLicense('CC BY 4.0')).toBe('Được nghe, tải và chia sẻ, kèm ghi tên nghệ sĩ.');
    expect(explainLicense('CC BY-NC-ND 3.0')).toBe('Được nghe, tải và chia sẻ, kèm ghi tên nghệ sĩ, không dùng để kinh doanh, không chỉnh sửa.');
    expect(explainLicense('CC BY-SA 4.0')).toContain('giữ cùng giấy phép');
    expect(explainLicense('CC0 (phạm vi công cộng)')).toContain('phạm vi công cộng');
    expect(explainLicense(null)).toBeNull();
    expect(explainLicense('Giấy phép lạ')).toBeNull();
  });
});
