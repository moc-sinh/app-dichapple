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
  const w = {now: Date.parse('2026-12-03T08:00:00Z'), sent: [], cache: new Map(), quota: 100, formulas: [], active: OWNER, ui: null};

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
    getSpreadsheetTimeZone: () => 'Asia/Ho_Chi_Minh',
  };

  class FakeDate extends Date {
    constructor(...a) { if (a.length) super(...a); else super(w.now); }
    static now() { return w.now; }
  }

  w.props = new Map();
  const context = {
    PropertiesService: {getScriptProperties: () => ({
      getProperty: k => w.props.get(k) || null,
      setProperty: (k, v) => w.props.set(k, v),
    })},
    console,
    Date: FakeDate,
    SpreadsheetApp: {
      getActive: () => book,
      // Only inside the Sheet (the editor open): from the web app it throws, as Apps Script does.
      getUi: () => {
        if (!w.ui) throw new Error('Cannot call SpreadsheetApp.getUi() from this context.');
        return w.ui;
      },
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
      // Only the pattern the script uses, in Vietnam's time.
      formatDate: (date, zone, pattern) => {
        if (zone !== 'Asia/Ho_Chi_Minh' || pattern !== 'dd/MM/yyyy') throw new Error('formatDate ' + zone + ' ' + pattern);
        const d = new Date(date.getTime() + 7 * 3600000);
        return String(d.getUTCDate()).padStart(2, '0') + '/' + String(d.getUTCMonth() + 1).padStart(2, '0') + '/' + d.getUTCFullYear();
      },
    },
    ContentService: {
      MimeType: {JSON: 'json'},
      createTextOutput: (text) => ({text, setMimeType() { return this; }}),
    },
    HtmlService: {
      createHtmlOutput: (html) => ({html, setTitle(t) { this.title = t; return this; }, addMetaTag() { return this; },
        setWidth(n) { this.width = n; return this; }, setHeight(n) { this.height = n; return this; }}),
    },
    ScriptApp: {getService: () => ({getUrl: () => URL})},
    Session: {getEffectiveUser: () => ({getEmail: () => OWNER}), getActiveUser: () => ({getEmail: () => w.active})},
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
  w.invites = () => book.getSheetByName('Mã mời');
  w.inviteRow = (code) => {
    const s = w.invites();
    for (let r = 2; r <= s.getLastRow(); r++) if (s.get(r, 2) === code) return r;
    return 0;
  };
  // The Sheet open in the owner's browser: menus and dialogs kept to look at.
  w.openSheet = () => {
    w.ui = {menus: [], dialogs: [],
      createMenu(title) {
        const menu = {title, items: [], addItem(label, fn) { this.items.push([label, fn]); return this; }, addToUi() { w.ui.menus.push(this); }};
        return menu;
      },
      showModalDialog(output, title) { this.dialogs.push({output, title}); }};
    return w.ui;
  };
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

// 7. Invite codes: the owner makes one in the Sheet, a phone unlocks with it at once.
const CODE = /^MS-[2-9A-HJ-NP-Z]{4}-[2-9A-HJ-NP-Z]{4}$/;
{
  const w = world();
  w.gs.setup();
  w.setting(SETTING_OPENAI, 'sk-owner');
  // The menu, and its dialog only inside the Sheet.
  const ui = w.openSheet();
  w.gs.onOpen();
  expect(ui.menus.length === 1 && ui.menus[0].title === 'MSTrans' && ui.menus[0].items[0][0] === 'Tạo mã mời…' &&
    ui.menus[0].items[0][1] === 'showInviteDialog', 'MSTrans menu: ' + JSON.stringify(ui.menus));
  w.gs.showInviteDialog();
  expect(ui.dialogs.length === 1 && ui.dialogs[0].title === 'Tạo mã mời' && ui.dialogs[0].output.html.includes('createInvite'), 'dialog shown');
  w.ui = null;
  let threw = false;
  try { w.gs.showInviteDialog(); } catch (e) { threw = true; }
  expect(threw, 'no dialog from outside the Sheet');

  const made = w.gs.createInvite('  Lan – kho ', 1);
  expect(CODE.test(made.code), 'code shape: ' + made.code);
  expect(made.name === 'Lan – kho' && made.devices === 1 && made.until === '10/12/2026', 'made: ' + JSON.stringify(made));
  expect(made.message.includes(made.code) && made.message.includes('Chào Lan – kho') && made.message.includes('10/12/2026'), 'message: ' + made.message);
  const inv = w.invites(), r = w.inviteRow(made.code);
  expect(inv.get(1, 1) === 'Tên' && inv.get(1, 2) === 'Mã mời' && r === 2, 'Mã mời sheet');
  expect(inv.get(r, 1) === 'Lan – kho' && inv.get(r, 3) === 1 && inv.get(r, 4) === 0 && inv.get(r, 7) === made.message, 'invite row');
  expect(inv.get(r, 5).getTime() === w.now + 7 * 86400000 && inv.get(r, 6).getTime() === w.now, 'until in 7 days');

  // Anyone else, through the public web app (google.script.run from the review page): refused.
  for (const who of ['', 'stranger@example.com']) {
    w.active = who;
    threw = false;
    try { w.gs.createInvite('X', 1); } catch (e) { threw = true; }
    expect(threw && inv.getLastRow() === 2, 'createInvite refused for "' + who + '"');
  }
  w.active = OWNER;
  for (const bad of [['', 1], ['A', 0], ['A', 21], ['A', 'x']]) {
    threw = false;
    try { w.gs.createInvite(bad[0], bad[1]); } catch (e) { threw = true; }
    expect(threw, 'refused: ' + JSON.stringify(bad));
  }
  const codes = new Set();
  for (let i = 0; i < 40; i++) codes.add(w.gs.createInvite('N' + i, 1).code);
  expect(codes.size === 40 && [...codes].every(c => CODE.test(c)), 'codes differ and keep the alphabet');

  // Unlocked at once, with the owner's keys; typed loosely.
  const p = phone();
  const loose = made.code.toLowerCase().replace(/-/g, ' ').replace(/^ms /, '');
  const opened = w.post({action: 'redeem', ...p, code: loose, platform: 'Windows 11 · Dell', app: '1.12.0'});
  expect(opened.ok && opened.status === 'approved' && opened.name === 'Lan – kho' && opened.keys && opened.keys.openai === 'sk-owner' &&
    opened.leaseDays === 3, 'redeemed: ' + JSON.stringify(opened));
  const row = w.row(p.device), sheet = w.devices();
  expect(sheet.get(row, 1) === 'Lan – kho' && sheet.get(row, 2) === '' && sheet.get(row, 3) === 'Đã duyệt' && sheet.get(row, 4) === 'Windows 11 · Dell',
    'device row');
  expect(sheet.get(row, 5) instanceof Date && sheet.get(row, 6) instanceof Date && sheet.get(row, 8) === '1.12.0' &&
    sheet.get(row, 9) === 'Mã mời ' + made.code, 'dates, version, note');
  expect(inv.get(r, 4) === 1, 'one device used');
  const told = w.sent[w.sent.length - 1];
  expect(told.to === OWNER && told.subject === 'MSTrans: Lan – kho vừa mở khoá app bằng mã mời' &&
    told.htmlBody.includes('Thu hồi') && told.body.includes('Windows 11 · Dell'), 'owner told: ' + JSON.stringify(told));
  const token = /[?&]t=([0-9a-f]{64})/.exec(told.body)[1];
  expect(w.post({action: 'status', ...p}).status === 'approved', 'status: approved');

  // The same phone again: nothing more used. Another phone: the code is used up.
  expect(w.post({action: 'redeem', ...p, code: made.code}).status === 'approved' && inv.get(r, 4) === 1, 'same phone again counts once');
  const q = phone();
  const full = w.post({action: 'redeem', ...q, code: made.code});
  expect(!full.ok && full.error === 'invite_used_up' && full.devices === 1 && !w.row(q.device), 'used up: ' + JSON.stringify(full));
  expect(w.post({action: 'redeem', device: p.device, secret: q.secret, code: made.code}).error === 'not_yours', 'another secret');

  // Revoked from the link, then invited again with a new code: unlocked again.
  expect(w.gs.decide(p.device, token, 'revoke') === 'Thu hồi' && w.post({action: 'status', ...p}).status === 'revoked', 'revoked');
  expect(w.post({action: 'redeem', ...p, code: made.code}).error === 'invite_used_up', 'the old code does not undo a revoke');
  const again = w.gs.createInvite('Lan – kho', 2);
  expect(w.post({action: 'redeem', ...p, code: again.code}).status === 'approved', 'a new code: approved again');
  expect(w.devices().getLastRow() === 2, 'still one row for the phone');

  // A whole Zalo message pasted.
  const two = w.post({action: 'redeem', ...q, code: 'Chào Lan, đây là mã mở khoá MSTrans của bạn: ' + again.code + '\nMở app MSTrans…'});
  expect(two.status === 'approved', 'message pasted: ' + JSON.stringify(two));
  expect(w.formulas.length === 0, 'no formula written');
}

// 8. What an invite refuses: wrong, cancelled, expired, guesses, and a phone that asked by email first.
{
  const w = world();
  w.gs.setup();
  const made = w.gs.createInvite('=Bình', 3);
  expect(w.invites().get(2, 1) === '=Bình' && w.formulas.length === 0, 'name kept as text');
  const p = phone();
  expect(w.post({action: 'redeem', ...p, code: 'MS-12'}).error === 'bad_code', 'too short');
  expect(w.post({action: 'redeem', ...p, code: 'MS-0OI1-ABCD'}).error === 'bad_code', 'letters not in the alphabet');
  expect(w.post({action: 'redeem', ...p, code: ''}).error === 'bad_code', 'empty');
  const wrongCode = made.code.slice(0, -1) + (made.code.endsWith('Z') ? 'Y' : 'Z');
  expect(w.post({action: 'redeem', ...p, code: wrongCode}).error === 'unknown_code', 'wrong code');
  expect(w.post({action: 'redeem', device: 'short', secret: p.secret, code: made.code}).error === 'bad_request', 'bad id');
  expect(!w.row(p.device), 'nothing written for a wrong code');

  // A phone that asked by email and waits: the invite approves it, keeping its email.
  w.post({action: 'request', ...p, email: 'binh@d.co', name: 'Bình'});
  const opened = w.post({action: 'redeem', ...p, code: made.code, platform: 'iPhone'});
  expect(opened.status === 'approved' && opened.name === '=Bình' && w.devices().get(w.row(p.device), 9) === 'Mã mời ' + made.code,
    'waiting phone approved: ' + JSON.stringify(opened));

  // Expired after 7 days; the owner can push the date.
  w.now += 7 * 86400000 + 60000;
  const late = phone();
  expect(w.post({action: 'redeem', ...late, code: made.code}).error === 'invite_expired', 'expired');
  w.invites().set(2, 5, new Date(w.now + 86400000));
  expect(w.post({action: 'redeem', ...late, code: made.code}).status === 'approved', 'the owner pushed the date');
  // Cancelled: the row deleted.
  w.invites().deleteRow(2);
  expect(w.post({action: 'redeem', ...phone(), code: made.code}).error === 'unknown_code', 'cancelled');

  // Ten tries an hour per phone.
  const g = phone();
  for (let i = 0; i < 10; i++) w.post({action: 'redeem', ...g, code: 'MS-2222-2222'});
  expect(w.post({action: 'redeem', ...g, code: 'MS-2222-2222'}).error === 'too_many_codes', 'eleventh try in an hour');
  // 300 wrong codes for the whole server: then even a right code waits.
  const fresh = w.gs.createInvite('C', 1);
  for (let i = 0; i < 300; i++) w.post({action: 'redeem', ...phone(), code: 'MS-3333-3333'});
  expect(w.post({action: 'redeem', ...phone(), code: fresh.code}).error === 'too_many_codes', 'too many wrong codes on the server');

  // The owner's email out for the day: the phone still unlocks.
  const w2 = world();
  w2.gs.setup();
  const c2 = w2.gs.createInvite('D', 1);
  w2.quota = 0;
  expect(w2.post({action: 'redeem', ...phone(), code: c2.code}).status === 'approved', 'unlocked without the owner email');
}

{
  const w = world(), p = phone(), proof = '225a635120a4770a718c40d429e437f37e9c0366f37a73048f6d6c1567724a6a';
  w.gs.setup();
  const admin = (id = p, value = proof) => w.post({action:'admin', ...id, proof:value, app:'Test', platform:'Test'});
  expect(admin().error === 'admin_disabled', 'no verifier = no admin access');
  const salt = 'ab'.repeat(16);
  w.props.set('ADMIN_V1', salt + ':' + w.gs.sha256_(salt + ':' + proof));
  expect(admin(p, '1234567').error === 'bad_request', 'no raw code');
  expect(admin(p, '0'.repeat(64)).error === 'admin_wrong' && !w.row(p.device), 'wrong code has no device');
  const opened = admin();
  expect(opened.status === 'approved' && opened.leaseDays > 0 && !w.sent.length, 'immediate access without email');
  expect(admin().status === 'approved' && w.devices().getLastRow() === 2, 'retry is idempotent');
  expect(admin({...p,secret:phone().secret}).error === 'not_yours', 'device secret bound');
  expect(!JSON.stringify([...w.devices().cells.values()]).includes(proof), 'no proof in sheet');
  w.devices().getRange(w.row(p.device), w.gs.COL.status).setValue(w.gs.STATUS.revoked);
  expect(w.post({action:'status', ...p}).status === 'revoked' && admin().error === 'admin_revoked', 'revocation wins');
  const q = phone();
  for(let i=0;i<5;i++) admin(q, 'e'.repeat(64));
  expect(admin(q).error === 'admin_wait', 'device retry limit');
  for(let i=0;i<20;i++) admin(phone(), 'd'.repeat(64));
  w.cache.clear();
  expect(admin(phone()).error === 'admin_wait', 'persistent limit across new device IDs and cache loss');
  w.now += 3600001;
  expect(admin(phone()).status === 'approved', 'retry after cooldown');
}

console.log(failures === 0 ? `Access server: ${checks} checks passed` : `Access server: ${failures} of ${checks} failed`);
process.exit(failures === 0 ? 0 : 1);
