// Runs MSTransAccess.gs against stand-ins for Google's services (a Sheet in memory, email kept in a
// list, a clock to move): every step of asking for access, approving, revoking, and what is refused.
//   node server/test/access-test.js
'use strict';
const vm = require('vm');
const fs = require('fs');
const path = require('path');
const crypto = require('crypto');

let failures = 0, checks = 0;
function expect(ok, what) {
  checks++;
  if (!ok) { failures++; console.log('FAIL:', what); }
}

const OWNER = 'owner@example.com';
const URL = 'https://script.google.com/macros/s/TEST/exec';

function world() {
  const w = {now: Date.parse('2026-12-03T08:00:00Z'), sent: [], cache: new Map(), quota: 100, formulas: []};

  class Range {
    constructor(sheet, row, col, rows, cols) { Object.assign(this, {sheet, row, col, rows, cols}); }
    getValues() {
      const out = [];
      for (let r = 0; r < this.rows; r++) {
        const line = [];
        for (let c = 0; c < this.cols; c++) line.push(this.sheet.get(this.row + r, this.col + c));
        out.push(line);
      }
      return out;
    }
    getValue() { return this.sheet.get(this.row, this.col); }
    setValues(values) {
      values.forEach((line, r) => line.forEach((v, c) => this.sheet.set(this.row + r, this.col + c, v)));
      return this;
    }
    setValue(v) {
      for (let r = 0; r < this.rows; r++) for (let c = 0; c < this.cols; c++) this.sheet.set(this.row + r, this.col + c, v);
      return this;
    }
    setFontWeight() { return this; }
    setDataValidation(rule) { this.sheet.validation = rule; return this; }
    getSheet() { return this.sheet; }
    getRow() { return this.row; }
    getLastRow() { return this.row + this.rows - 1; }
    getColumn() { return this.col; }
    getLastColumn() { return this.col + this.cols - 1; }
  }

  class Sheet {
    constructor(name) { this.name = name; this.cells = new Map(); this.hidden = []; }
    key(r, c) { return r + ':' + c; }
    get(r, c) { const v = this.cells.get(this.key(r, c)); return v === undefined ? '' : v; }
    set(r, c, v) {
      // As Sheets does: text starting with "=" is a formula; with "'" it is text, shown without the quote.
      if (typeof v === 'string' && v.startsWith('=')) w.formulas.push(v);
      if (typeof v === 'string' && v.startsWith("'")) v = v.slice(1);
      if (v === '' || v === null || v === undefined) this.cells.delete(this.key(r, c));
      else this.cells.set(this.key(r, c), v);
    }
    getName() { return this.name; }
    getLastRow() {
      let last = 0;
      for (const k of this.cells.keys()) last = Math.max(last, Number(k.split(':')[0]));
      return last;
    }
    getMaxRows() { return 1000; }
    getRange(row, col, rows = 1, cols = 1) {
      if (row < 1 || col < 1 || rows < 1 || cols < 1) throw new Error('bad range ' + [row, col, rows, cols]);
      return new Range(this, row, col, rows, cols);
    }
    appendRow(values) {
      const row = this.getLastRow() + 1;
      values.forEach((v, c) => this.set(row, c + 1, v));
      return this;
    }
    setFrozenRows() { return this; }
    hideColumns(col, n) { this.hidden.push([col, n]); return this; }
    deleteRow(row) {
      const moved = new Map();
      for (const [k, v] of this.cells) {
        const [r, c] = k.split(':').map(Number);
        if (r < row) moved.set(k, v);
        else if (r > row) moved.set((r - 1) + ':' + c, v);
      }
      this.cells = moved;
    }
  }

  const sheets = [];
  const book = {
    getSheetByName: name => sheets.find(s => s.name === name) || null,
    insertSheet: (name, index) => {
      const s = new Sheet(name);
      if (index === undefined) sheets.push(s); else sheets.splice(index, 0, s);
      return s;
    },
    getUrl: () => 'https://docs.google.com/spreadsheets/d/TEST/edit',
  };

  class FakeDate extends Date {
    constructor(...a) { if (a.length) super(...a); else super(w.now); }
    static now() { return w.now; }
  }

  const context = {
    console,
    Date: FakeDate,
    SpreadsheetApp: {
      getActive: () => book,
      newDataValidation: () => {
        const rule = {};
        const builder = {
          requireValueInList: (list) => { rule.list = list; return builder; },
          setAllowInvalid: (b) => { rule.allowInvalid = b; return builder; },
          build: () => rule,
        };
        return builder;
      },
    },
    MailApp: {
      sendEmail: (o) => {
        if (w.quota <= 0) throw new Error('Service invoked too many times for one day: email.');
        w.quota--;
        w.sent.push(o);
      },
      getRemainingDailyQuota: () => w.quota,
    },
    CacheService: {
      getScriptCache: () => ({
        get: (k) => {
          const e = w.cache.get(k);
          return e && e.until > w.now ? e.value : null;
        },
        put: (k, value, seconds) => {
          if (seconds > 21600) throw new Error('cache expiry over 6 hours');
          w.cache.set(k, {value, until: w.now + seconds * 1000});
        },
      }),
    },
    LockService: {getScriptLock: () => ({waitLock: () => {}, releaseLock: () => {}})},
    Utilities: {
      DigestAlgorithm: {SHA_256: 'sha256'},
      Charset: {UTF_8: 'utf8'},
      computeDigest: (alg, text) => Array.from(crypto.createHash('sha256').update(text, 'utf8').digest()).map(b => (b > 127 ? b - 256 : b)),
      getUuid: () => crypto.randomUUID(),
    },
    ContentService: {
      MimeType: {JSON: 'json'},
      createTextOutput: (text) => ({text, setMimeType() { return this; }}),
    },
    HtmlService: {
      createHtmlOutput: (html) => ({html, setTitle(t) { this.title = t; return this; }, addMetaTag() { return this; }}),
    },
    ScriptApp: {getService: () => ({getUrl: () => URL})},
    Session: {getEffectiveUser: () => ({getEmail: () => OWNER})},
  };
  vm.createContext(context);
  vm.runInContext(fs.readFileSync(path.join(__dirname, '..', 'MSTransAccess.gs'), 'utf8'), context, {filename: 'MSTransAccess.gs'});
  w.gs = context;
  w.book = book;
  w.post = (body) => JSON.parse(context.doPost({postData: {contents: typeof body === 'string' ? body : JSON.stringify(body)}}).text);
  w.get = (parameter) => context.doGet({parameter});
  w.devices = () => book.getSheetByName('Thiết bị');
  w.settings = () => book.getSheetByName('Cài đặt');
  w.row = (device) => {
    const s = w.devices();
    for (let r = 2; r <= s.getLastRow(); r++) if (s.get(r, 10) === device) return r;
    return 0;
  };
  w.setting = (label, value) => {
    const s = w.settings();
    for (let r = 1; r <= s.getLastRow(); r++) if (s.get(r, 1) === label) return s.set(r, 2, value);
    throw new Error('no setting ' + label);
  };
  w.codeIn = (mail) => /(\d{6})/.exec(mail.subject)[1];
  return w;
}

function phone() {
  return {device: crypto.randomUUID(), secret: crypto.randomBytes(32).toString('base64url')};
}

const SETTING_OPENAI = 'Key OpenAI cấp cho máy được duyệt';
const SETTING_DAYS = 'Số ngày app chạy tiếp khi không kiểm tra được quyền (1-30)';

// 1. Setup makes both sheets once, with the owner's email; running it again changes nothing.
{
  const w = world();
  w.gs.setup();
  const devices = w.devices(), settings = w.settings();
  expect(devices && settings, 'both sheets made');
  expect(devices.get(1, 1) === 'Tên' && devices.get(1, 3) === 'Trạng thái' && devices.get(1, 10) === 'Mã máy', 'headers');
  expect(JSON.stringify(devices.hidden) === JSON.stringify([[10, 6]]), 'hidden columns: ' + JSON.stringify(devices.hidden));
  expect(devices.validation && devices.validation.list.length === 5 && devices.validation.allowInvalid === false, 'Trạng thái is a list');
  expect(settings.get(1, 1) === 'Email nhận yêu cầu duyệt' && settings.get(1, 2) === OWNER, 'owner email filled in');
  w.setting(SETTING_OPENAI, 'sk-owner');
  w.gs.setup();
  expect(settings.getLastRow() === 5 && settings.get(2, 2) === 'sk-owner', 'setup again keeps what the owner wrote');
}

// 2. The whole way: ask, the code by email, approval by the owner's link, revoked in the Sheet.
{
  const w = world();
  w.gs.setup();
  w.setting(SETTING_OPENAI, '  sk-owner-key  ');
  const p = phone();
  const asked = w.post({action: 'request', ...p, email: ' Lan.Nguyen@Gmail.com ', name: '  Lan  Nguyễn ', platform: 'Android 15 · Pixel 8', app: '1.8.0'});
  expect(asked.ok && asked.status === 'verify' && asked.email === 'lan.nguyen@gmail.com', 'asked: ' + JSON.stringify(asked));
  expect(w.sent.length === 1 && w.sent[0].to === 'lan.nguyen@gmail.com' && /^Mã xác minh MSTrans: \d{6}$/.test(w.sent[0].subject), 'code mailed');
  const code = w.codeIn(w.sent[0]);
  expect(w.sent[0].body.includes(code) && w.sent[0].body.includes('Lan Nguyễn'), 'code in the body');
  const row = w.row(p.device), sheet = w.devices();
  expect(row === 2, 'one row');
  expect(sheet.get(row, 1) === 'Lan Nguyễn' && sheet.get(row, 3) === 'Chờ xác minh email' && sheet.get(row, 4) === 'Android 15 · Pixel 8', 'row written');
  const kept = JSON.stringify([...sheet.cells.values()]);
  expect(!kept.includes(p.secret) && !kept.includes(code), 'neither the secret nor the code is kept, only hashes');

  expect(w.post({action: 'status', ...p}).status === 'verify', 'status: verify');
  const wrong = w.post({action: 'verify', ...p, code: code === '000000' ? '111111' : '000000'});
  expect(!wrong.ok && wrong.error === 'wrong_code' && wrong.left === 4, 'wrong code: ' + JSON.stringify(wrong));
  const other = phone();
  expect(w.post({action: 'verify', device: p.device, secret: other.secret, code}).error === 'not_yours', 'another secret cannot verify');

  const verified = w.post({action: 'verify', ...p, code: ' ' + code.slice(0, 3) + ' ' + code.slice(3) + ' '});
  expect(verified.ok && verified.status === 'pending' && !verified.keys, 'verified, waiting: ' + JSON.stringify(verified));
  const toOwner = w.sent[1];
  expect(toOwner && toOwner.to === OWNER && toOwner.subject === 'MSTrans: Lan Nguyễn xin quyền dùng app', 'owner told');
  const link = /href="([^"]*review=[^"]*)"/.exec(toOwner.htmlBody)[1].replace(/&amp;/g, '&');
  const token = /[?&]t=([0-9a-f]{64})/.exec(link)[1];
  expect(link.startsWith(URL + '?review=' + p.device + '&t='), 'link to the review page: ' + link);
  expect(toOwner.body.includes(link) && toOwner.htmlBody.includes('lan.nguyen@gmail.com'), 'link and email in both bodies');
  expect(w.post({action: 'status', ...p}).status === 'pending', 'status: pending');
  expect(w.post({action: 'verify', ...p, code}).status === 'pending', 'verifying again changes nothing');

  // Opening the link decides nothing; a wrong token shows nothing.
  const page = w.get({review: p.device, t: token}).html;
  expect(page.includes('Lan Nguyễn') && page.includes("go('approve')") && page.includes("go('reject')"), 'review page');
  expect(sheet.get(row, 3) === 'Chờ duyệt', 'still waiting after the page was opened');
  const badToken = token.slice(0, 63) + (token[63] === 'a' ? 'b' : 'a');
  expect(w.get({review: p.device, t: badToken}).html.includes('không còn dùng được'), 'wrong token');
  expect(w.get({}).html.includes('đang chạy'), 'the plain address');
  let threw = false;
  try { w.gs.decide(p.device, badToken, 'approve'); } catch (e) { threw = true; }
  expect(threw && sheet.get(row, 3) === 'Chờ duyệt', 'a wrong token approves nothing');
  threw = false;
  try { w.gs.decide(p.device, token, 'delete'); } catch (e) { threw = true; }
  expect(threw, 'unknown decision');

  expect(w.gs.decide(p.device, token, 'approve') === 'Đã duyệt', 'approved');
  expect(sheet.get(row, 6) instanceof Date, 'decision date');
  // The last check is written at most every 10 minutes.
  w.now += 11 * 60000;
  const approved = w.post({action: 'status', ...p, app: '1.8.1'});
  expect(approved.ok && approved.status === 'approved' && approved.leaseDays === 3 && approved.name === 'Lan Nguyễn', 'status approved: ' + JSON.stringify(approved));
  expect(approved.keys && approved.keys.openai === 'sk-owner-key' && approved.keys.soniox === '' && approved.keys.google === '', 'keys for the approved phone');
  expect(sheet.get(row, 8) === '1.8.1' && sheet.get(row, 7) instanceof Date, 'last check and version noted');
  expect(w.post({action: 'status', device: p.device, secret: other.secret}).error === 'not_yours', 'status with another secret');
  const again = w.post({action: 'request', ...p, email: 'lan.nguyen@gmail.com', name: 'Lan'});
  expect(again.status === 'approved' && w.sent.length === 2, 'asking again once approved sends nothing');

  // The review page now offers to revoke.
  expect(w.get({review: p.device, t: token}).html.includes("go('revoke')"), 'revoke button');
  // Revoked in the Sheet (the owner picks Thu hồi): no keys.
  sheet.set(row, 3, 'Thu hồi');
  w.gs.onEdit({range: sheet.getRange(row, 3)});
  const revoked = w.post({action: 'status', ...p});
  expect(revoked.status === 'revoked' && !revoked.keys, 'revoked: ' + JSON.stringify(revoked));
  // Approved again from the link, then the row deleted: unknown.
  expect(w.gs.decide(p.device, token, 'approve') === 'Đã duyệt' && w.post({action: 'status', ...p}).status === 'approved', 'approved again');
  sheet.deleteRow(row);
  expect(w.post({action: 'status', ...p}).status === 'unknown', 'deleted row: unknown');
  expect(w.formulas.length === 0, 'no formula written');
}

// 3. Codes: tries, expiry, a new code; what is refused.
{
  const w = world();
  w.gs.setup();
  const p = phone();
  w.post({action: 'request', ...p, email: 'a@b.co', name: 'A'});
  let code = w.codeIn(w.sent[0]);
  const bad = code === '123456' ? '654321' : '123456';
  for (let i = 0; i < 4; i++) w.post({action: 'verify', ...p, code: bad});
  const fifth = w.post({action: 'verify', ...p, code: bad});
  expect(fifth.error === 'too_many_tries', 'fifth wrong code: ' + JSON.stringify(fifth));
  expect(w.post({action: 'verify', ...p, code}).error === 'too_many_tries', 'even the right code after five wrong ones');
  w.post({action: 'request', ...p, email: 'a@b.co', name: 'A'});
  code = w.codeIn(w.sent[1]);
  w.now += 16 * 60000;
  expect(w.post({action: 'verify', ...p, code}).error === 'code_expired', 'code expired after 15 minutes');
  w.post({action: 'request', ...p, email: 'a@b.co', name: 'A'});
  code = w.codeIn(w.sent[2]);
  expect(w.post({action: 'verify', ...p, code: code}).status === 'pending', 'a new code works');
  expect(w.post({action: 'verify', ...p, code: '12a456'}).error === 'wrong_code', 'not six digits');
  expect(w.post({action: 'verify', device: phone().device, secret: p.secret, code}).status === 'unknown', 'unknown phone');

  expect(w.post({action: 'request', ...p, email: 'not an email', name: 'A'}).error === 'bad_email', 'bad email');
  expect(w.post({action: 'request', ...p, email: 'x"y@b.co', name: 'A'}).error === 'bad_email', 'quote in email');
  expect(w.post({action: 'request', ...p, email: 'a@b.co', name: '   '}).error === 'bad_name', 'no name');
  expect(w.post({action: 'request', device: 'short', secret: p.secret, email: 'a@b.co', name: 'A'}).error === 'bad_request', 'bad id');
  expect(w.post({action: 'request', device: p.device, secret: 'short', email: 'a@b.co', name: 'A'}).error === 'bad_request', 'bad secret');
  expect(w.post('{not json').error === 'bad_request', 'not JSON');
  expect(w.post({action: 'delete'}).error === 'bad_request', 'unknown action');
  expect(w.post({action: 'status', device: p.device}).error === 'bad_request', 'status without a secret');
}

// 4. Limits: per phone, per email, the day's email; and a phone that is someone else's.
{
  const w = world();
  w.gs.setup();
  const p = phone();
  for (let i = 0; i < 5; i++) expect(w.post({action: 'request', ...p, email: 'c@d.co', name: 'C'}).ok, 'request ' + i);
  expect(w.post({action: 'request', ...p, email: 'c@d.co', name: 'C'}).error === 'too_many', 'sixth request in an hour');
  w.now += 3601 * 1000;
  expect(w.post({action: 'request', ...p, email: 'e@d.co', name: 'C'}).ok, 'an hour later, another email');
  const q = phone();
  for (let i = 0; i < 4; i++) w.post({action: 'request', ...q, email: 'c@d.co', name: 'C'});
  // c@d.co: five from p before, so another phone is refused for it today.
  expect(w.post({action: 'request', ...q, email: 'c@d.co', name: 'C'}).error === 'too_many', 'five a day per email');
  const r = phone();
  w.post({action: 'request', ...r, email: 'f@d.co', name: 'F'});
  expect(w.post({action: 'request', device: r.device, secret: p.secret, email: 'f@d.co', name: 'F'}).error === 'not_yours',
    'a phone id with another secret');
  w.quota = 3;
  expect(w.post({action: 'request', ...phone(), email: 'g@d.co', name: 'G'}).error === 'busy', 'out of email for the day');
}

// 5. What people type never becomes a formula or HTML; settings read loosely.
{
  const w = world();
  w.gs.setup();
  w.setting(SETTING_DAYS, 99);
  const p = phone();
  w.post({action: 'request', ...p, email: 'h@d.co', name: '=IMPORTXML("http://x","//a")<script>', platform: '+cmd', app: '@1'});
  const row = w.row(p.device), sheet = w.devices();
  expect(w.formulas.length === 0 && sheet.get(row, 1).startsWith('=IMPORTXML'), 'name kept as text');
  expect(sheet.get(row, 4) === '+cmd' && sheet.get(row, 8) === '@1', 'platform and version as text');
  w.post({action: 'verify', ...p, code: w.codeIn(w.sent[0])});
  const html = w.sent[1].htmlBody;
  expect(!html.includes('<script>') && html.includes('&lt;script&gt;'), 'escaped in the email');
  const token = /[?&]t=([0-9a-f]{64})/.exec(w.sent[1].body)[1];
  const page = w.get({review: p.device, t: token}).html;
  expect(page.includes('&lt;script&gt;') && (page.match(/<script>/g) || []).length === 1, 'escaped on the page');
  w.gs.decide(p.device, token, 'approve');
  expect(w.post({action: 'status', ...p}).leaseDays === 3, 'days out of range: 3');
  w.setting(SETTING_DAYS, 7);
  expect(w.post({action: 'status', ...p}).leaseDays === 7, 'days set: 7');
  for (const [typed, state] of [['đã duyệt', 'approved'], ['Đã duyệt', 'approved'], ['Duyệt', 'approved'], ['Chờ duyệt', 'pending'],
    ['Chờ xác minh email', 'verify'], ['thu hồi', 'revoked'], ['Từ chối', 'rejected'], ['ok', 'rejected'],
    ['Đã duyệt'.normalize('NFD'), 'approved']]) {
    expect(w.gs.stateOf_(typed) === state, `"${typed}" reads as ${state}`);
  }
  // onEdit: a decision typed in the Sheet is dated; anything else is left alone.
  sheet.set(row, 6, '');
  sheet.set(row, 3, 'Từ chối');
  w.gs.onEdit({range: sheet.getRange(row, 1, 1, 9)});
  expect(sheet.get(row, 6) instanceof Date, 'decision dated');
  sheet.set(row, 6, '');
  w.gs.onEdit({range: sheet.getRange(row, 9)});
  w.gs.onEdit({range: {}});
  w.gs.onEdit(undefined);
  expect(sheet.get(row, 6) === '', 'a note edited: no date');
}

// 6. The owner's address can be changed in the Sheet.
{
  const w = world();
  w.gs.setup();
  w.setting('Email nhận yêu cầu duyệt', 'boss@example.com');
  const p = phone();
  w.post({action: 'request', ...p, email: 'i@d.co', name: 'I'});
  w.post({action: 'verify', ...p, code: w.codeIn(w.sent[0])});
  expect(w.sent[1].to === 'boss@example.com', 'approval asked of the address set');
}

console.log(failures === 0 ? `Access server: ${checks} checks passed` : `Access server: ${failures} of ${checks} failed`);
process.exit(failures === 0 ? 0 : 1);
