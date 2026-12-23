/**
 * Vẽ biểu tượng ứng dụng từ chính mẫu gạch "hoa bốn cánh" của giao diện.
 * Chạy: node scripts/make-icons.js  (cần Playwright + Chromium, chỉ dùng lúc phát triển).
 */
const path = require('path');
const { chromium } = require('playwright');

const C = { than: '#101718', coVit: '#1F6F6B', nga: '#EFE9DC', vangDat: '#D8A548', ink: '#222B2D' };
const CORNERS = [[0, 0], [100, 0], [100, 100], [0, 100]];

function tile(ground, petal, disc, dot) {
  const petals = CORNERS.map(([x, y]) => `<path d="M50 50 Q50 ${y} ${x} ${y} Q${x} 50 50 50 Z" fill="${petal}"/>`).join('');
  const discs = CORNERS.map(([x, y]) => `<circle cx="${x}" cy="${y}" r="20" fill="${disc}"/>`).join('');
  return `<rect width="100" height="100" fill="${ground}"/>${petals}${discs}<circle cx="50" cy="50" r="9" fill="${dot}"/>`;
}

/** Bốn viên ghép lại: bốn cánh hoa chụm về tâm quanh một nhụy vàng đất. */
function floor(colors, clip = '') {
  const t = tile(...colors);
  const cells = [[0, 0], [100, 0], [0, 100], [100, 100]].map(([x, y]) => `<g transform="translate(${x} ${y})">${t}</g>`).join('');
  const grout = `<path d="M100 0V200M0 100H200" stroke="rgba(16,23,24,.3)" stroke-width="1.4"/>`;
  return `<g ${clip}>${cells}${grout}</g>`;
}

const full = [C.coVit, C.nga, C.vangDat, C.ink];
const svg = (inner, size = 1024, view = '0 0 200 200') =>
  `<svg xmlns="http://www.w3.org/2000/svg" width="${size}" height="${size}" viewBox="${view}">${inner}</svg>`;

// Lớp trước của biểu tượng Android nằm gọn trong vùng an toàn (66% ở giữa).
const inset = (inner, scale) => {
  const o = (200 - 200 * scale) / 2;
  return `<defs><clipPath id="r"><rect width="200" height="200" rx="26"/></clipPath></defs><g transform="translate(${o} ${o}) scale(${scale})">${inner}</g>`;
};

const files = {
  'icon.png': { size: 1024, body: svg(floor(full)), opaque: true },
  'android-icon-foreground.png': { size: 1024, body: svg(inset(floor(full, 'clip-path="url(#r)"'), 0.56)) },
  'android-icon-monochrome.png': {
    size: 1024,
    body: svg(inset(floor(['none', '#fff', '#fff', 'none'], 'clip-path="url(#r)"').replace(/<path d="M100 0V200M0 100H200"[^>]*>/, ''), 0.56)),
  },
  'splash-icon.png': { size: 512, body: svg(`<defs><clipPath id="r"><rect width="200" height="200" rx="26"/></clipPath></defs>${floor(full, 'clip-path="url(#r)"')}`, 512) },
  'favicon.png': { size: 64, body: svg(`<defs><clipPath id="r"><rect width="200" height="200" rx="40"/></clipPath></defs>${floor(full, 'clip-path="url(#r)"')}`, 64) },
};

(async () => {
  const browser = await chromium.launch();
  for (const [name, f] of Object.entries(files)) {
    const page = await browser.newPage({ viewport: { width: f.size, height: f.size }, deviceScaleFactor: 1 });
    await page.setContent(`<html><body style="margin:0;background:${f.opaque ? C.than : 'transparent'}">${f.body}</body></html>`);
    await page.screenshot({ path: path.join(__dirname, '..', 'assets', 'images', name), omitBackground: !f.opaque });
    await page.close();
    console.log('wrote', name);
  }
  await browser.close();
})();
