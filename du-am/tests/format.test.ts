import { formatBytes, formatCount, formatDuration, hashSeed, safeFileName } from '@/utils/format';

describe('formatDuration', () => {
  it('viết phút:giây và giờ:phút:giây', () => {
    expect(formatDuration(187)).toBe('3:07');
    expect(formatDuration(3765)).toBe('1:02:45');
    expect(formatDuration(0)).toBe('0:00');
    expect(formatDuration(59.9)).toBe('0:59');
  });
  it('không bịa thời lượng khi nguồn không cho biết', () => {
    expect(formatDuration(null)).toBe('–:––');
    expect(formatDuration(undefined)).toBe('–:––');
    expect(formatDuration(NaN)).toBe('–:––');
    expect(formatDuration(-3)).toBe('–:––');
  });
});

describe('formatBytes', () => {
  const MB = 1024 * 1024;
  it('dùng dấu phẩy thập phân kiểu Việt', () => {
    expect(formatBytes(7.5 * MB)).toBe('7,5 MB');
    expect(formatBytes(1.2 * 1024 * MB)).toBe('1,2 GB');
  });
  it('làm tròn ở mức đọc được', () => {
    expect(formatBytes(84.4 * MB)).toBe('84 MB');
    expect(formatBytes(3 * MB)).toBe('3 MB');
    expect(formatBytes(500 * 1024)).toBe('500 KB');
    expect(formatBytes(10)).toBe('1 KB');
  });
  it('trả 0 MB cho giá trị trống', () => {
    expect(formatBytes(0)).toBe('0 MB');
    expect(formatBytes(null)).toBe('0 MB');
  });
});

describe('formatCount', () => {
  it('rút gọn nghìn và triệu', () => {
    expect(formatCount(950)).toBe('950');
    expect(formatCount(7400)).toBe('7,4 N');
    expect(formatCount(45_600)).toBe('46 N');
    expect(formatCount(1_200_000)).toBe('1,2 Tr');
    expect(formatCount(null)).toBe('');
  });
});

describe('hashSeed', () => {
  it('ổn định và phân biệt được các chuỗi', () => {
    expect(hashSeed('audius:abc')).toBe(hashSeed('audius:abc'));
    expect(hashSeed('audius:abc')).not.toBe(hashSeed('audius:abd'));
    expect(Number.isInteger(hashSeed('x'))).toBe(true);
    expect(hashSeed('x')).toBeGreaterThanOrEqual(0);
  });
});

describe('safeFileName', () => {
  it('bỏ dấu tiếng Việt và ký tự lạ', () => {
    expect(safeFileName('Đêm nằm mơ phố')).toBe('Dem-nam-mo-pho');
    expect(safeFileName('archive:album/01 - Bài/hát?.mp3')).toBe('archive-album-01-Bai-hat-mp3');
  });
  it('luôn trả về tên dùng được', () => {
    expect(safeFileName('')).toBe('bai-hat');
    expect(safeFileName('///')).toBe('bai-hat');
    expect(safeFileName('a'.repeat(200)).length).toBe(60);
  });
});
