/** Giải thích nhãn giấy phép Creative Commons bằng tiếng Việt thường ngày. */
export function explainLicense(label: string | null): string | null {
  if (!label) return null;
  if (/CC0|công cộng/i.test(label)) return 'Tác phẩm thuộc phạm vi công cộng: nghe, tải và dùng lại tự do.';
  const m = /^CC ([A-Z-]+)/.exec(label);
  if (!m) return null;
  const parts = m[1].split('-');
  const rules = ['Được nghe, tải và chia sẻ, kèm ghi tên nghệ sĩ'];
  if (parts.includes('NC')) rules.push('không dùng để kinh doanh');
  if (parts.includes('ND')) rules.push('không chỉnh sửa');
  if (parts.includes('SA')) rules.push('bản phái sinh phải giữ cùng giấy phép');
  return `${rules.join(', ')}.`;
}
