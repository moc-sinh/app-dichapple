/** 3:07, 1:02:45 */
export function formatDuration(totalSeconds: number | null | undefined): string {
  if (totalSeconds == null || !Number.isFinite(totalSeconds) || totalSeconds < 0) return '–:––';
  const s = Math.floor(totalSeconds);
  const h = Math.floor(s / 3600);
  const m = Math.floor((s % 3600) / 60);
  const sec = String(s % 60).padStart(2, '0');
  return h > 0 ? `${h}:${String(m).padStart(2, '0')}:${sec}` : `${m}:${sec}`;
}

/** 84 MB, 1,2 GB — dấu phẩy thập phân theo tiếng Việt. */
export function formatBytes(bytes: number | null | undefined): string {
  if (bytes == null || !Number.isFinite(bytes) || bytes <= 0) return '0 MB';
  const mb = bytes / (1024 * 1024);
  if (mb < 1) return `${Math.max(1, Math.round(bytes / 1024))} KB`;
  if (mb < 1024) return `${mb < 10 ? vi(mb, 1) : Math.round(mb)} MB`;
  return `${vi(mb / 1024, 1)} GB`;
}

/** 7,4 N lượt nghe · 1,2 Tr */
export function formatCount(n: number | null | undefined): string {
  if (n == null || !Number.isFinite(n)) return '';
  if (n < 1000) return String(Math.round(n));
  if (n < 1_000_000) return `${vi(n / 1000, n < 10_000 ? 1 : 0)} N`;
  return `${vi(n / 1_000_000, 1)} Tr`;
}

function vi(value: number, digits: number): string {
  return value.toFixed(digits).replace(/\.0$/, '').replace('.', ',');
}

/** Chuỗi bất kỳ → số nguyên 32 bit ổn định, dùng làm hạt giống vẽ gạch. */
export function hashSeed(input: string): number {
  let h = 2166136261;
  for (let i = 0; i < input.length; i++) {
    h ^= input.charCodeAt(i);
    h = Math.imul(h, 16777619);
  }
  return h >>> 0;
}

/** Tên tệp an toàn trên cả Android lẫn iOS. */
export function safeFileName(input: string): string {
  const cleaned = input
    .normalize('NFKD')
    .replace(/[\u0300-\u036f]/g, '')
    .replace(/đ/g, 'd')
    .replace(/Đ/g, 'D')
    .replace(/[^a-zA-Z0-9]+/g, '-')
    .replace(/^-+|-+$/g, '')
    .slice(0, 60);
  return cleaned || 'bai-hat';
}
