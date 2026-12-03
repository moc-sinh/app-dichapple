/**
 * MSTrans: quyền dùng app do chủ cấp.
 *
 * Lives in the owner's Google Sheet (Tiện ích mở rộng › Apps Script), deployed as a web app
 * (Execute as: Me, Who has access: Anyone). Nothing secret is in this file: the owner's email and
 * the keys handed to approved phones are in the Sheet, which only the owner can open.
 *
 * 1. The app asks for access with a name and an email (`request`): a 6-digit code goes to that
 *    email, so the email is the requester's own.
 * 2. The code typed in the app (`verify`) sends the owner an email with a link to approve or refuse.
 *    He can also change the Trạng thái cell in the Sheet.
 * 3. The app asks for its status now and then (`status`): approved, it works for a few days without
 *    asking again; revoked, refused or deleted from the Sheet, it stops at once.
 *
 * Each phone has its own random id and secret (only the secret's hash is kept here): knowing this
 * web app's address is not enough to pass for a phone. Functions ending in "_" cannot be called
 * from a page (google.script.run); the others are this web app's doors and check what they are given.
 */

var DEVICES = 'Thiết bị';
var SETTINGS = 'Cài đặt';

var STATUS = {
  verify: 'Chờ xác minh email',
  pending: 'Chờ duyệt',
  approved: 'Đã duyệt',
  rejected: 'Từ chối',
  revoked: 'Thu hồi',
};

/** The Thiết bị sheet's columns (1-based). The owner edits Trạng thái and Ghi chú; J to O are hidden. */
var COL = {
  name: 1, email: 2, status: 3, phone: 4, asked: 5, decided: 6, checked: 7, app: 8, note: 9,
  device: 10, secretHash: 11, codeHash: 12, codeUntil: 13, tries: 14, token: 15,
};
var COLUMNS = 15;
var HEADERS = ['Tên', 'Email', 'Trạng thái', 'Máy', 'Ngày xin', 'Ngày duyệt', 'Lần kiểm tra cuối', 'Phiên bản app',
  'Ghi chú', 'Mã máy', 'secret (băm)', 'mã (băm)', 'mã hết hạn', 'số lần nhập mã', 'link duyệt'];

/** The Cài đặt sheet: a label in A, its value in B. Found by label, so rows can be moved. */
var SETTING = {
  owner: 'Email nhận yêu cầu duyệt',
  openai: 'Key OpenAI cấp cho máy được duyệt',
  soniox: 'Key Soniox cấp cho máy được duyệt',
  google: 'Key Google cấp cho máy được duyệt',
  days: 'Số ngày app chạy tiếp khi không kiểm tra được quyền (1-30)',
};

var CODE_MINUTES = 15;
var CODE_TRIES = 5;

// The web app's doors

function doPost(e) {
  var body;
  try {
    body = JSON.parse((e && e.postData && e.postData.contents) || '');
  } catch (err) {
    return json_({ok: false, error: 'bad_request'});
  }
  if (!body || typeof body !== 'object') return json_({ok: false, error: 'bad_request'});
  try {
    if (body.action === 'request') return json_(request_(body));
    if (body.action === 'verify') return json_(verify_(body));
    if (body.action === 'status') return json_(status_(body));
    return json_({ok: false, error: 'bad_request'});
  } catch (err) {
    console.error(err && err.stack || err);
    return json_({ok: false, error: 'server'});
  }
}

/** The owner's link from the email: the request, and buttons to decide. Opening it decides nothing. */
function doGet(e) {
  var p = (e && e.parameter) || {};
  if (!p.review) return page_('MSTrans', '<p>Máy chủ cấp quyền MSTrans đang chạy.</p>');
  var found = findWithToken_(String(p.review), String(p.t || ''));
  if (!found) return page_('MSTrans', '<p>Link này không còn dùng được. Mở Sheet MSTrans để xem và đổi Trạng thái.</p>');
  return page_('Duyệt MSTrans', reviewHtml_(found.record, String(p.review), String(p.t || '')));
}

/**
 * A button on the review page (google.script.run): approve, refuse or revoke one phone. Only with
 * the link's token, which is only in the owner's email.
 */
function decide(device, token, decision) {
  var to = {approve: 'approved', reject: 'rejected', revoke: 'revoked'}[decision];
  if (!to) throw new Error('Không rõ việc cần làm.');
  return withLock_(function () {
    var found = findWithToken_(String(device), String(token));
    if (!found) throw new Error('Link này không còn dùng được.');
    var sheet = found.sheet, row = found.row;
    sheet.getRange(row, COL.status).setValue(STATUS[to]);
    sheet.getRange(row, COL.decided).setValue(new Date());
    return STATUS[to];
  });
}

/** Run once from the editor (Chạy › setup): makes the two sheets and asks for the permissions. */
function setup() {
  withLock_(function () {
    devicesSheet_();
    settingsSheet_();
  });
  // Asks for the permission to send email now, while the owner is at the editor.
  MailApp.getRemainingDailyQuota();
}

/** The owner changed Trạng thái in the Sheet: the date of the decision is noted. */
function onEdit(e) {
  if (!e || !e.range || typeof e.range.getSheet !== 'function') return;
  var range = e.range;
  if (range.getSheet().getName() !== DEVICES || range.getColumn() > COL.status || range.getLastColumn() < COL.status) return;
  var sheet = range.getSheet();
  for (var row = Math.max(range.getRow(), 2); row <= range.getLastRow(); row++) {
    var status = stateOf_(sheet.getRange(row, COL.status).getValue());
    if (status === 'approved' || status === 'rejected' || status === 'revoked') {
      sheet.getRange(row, COL.decided).setValue(new Date());
    }
  }
}

// The app's requests

function request_(b) {
  var device = deviceId_(b.device), secret = secret_(b.secret);
  if (!device || !secret) return {ok: false, error: 'bad_request'};
  var email = email_(b.email);
  if (!email) return {ok: false, error: 'bad_email'};
  var name = text_(b.name, 60);
  if (!name) return {ok: false, error: 'bad_name'};
  if (!allow_('request:' + device, 5, 3600) || !allow_('request:' + email, 5, 86400)) return {ok: false, error: 'too_many'};
  return withLock_(function () {
    var sheet = devicesSheet_();
    var row = findRow_(sheet, device);
    var hash = sha256_(secret);
    if (row) {
      var record = read_(sheet, row);
      if (record.secretHash !== hash) return {ok: false, error: 'not_yours'};
      var state = stateOf_(record.status);
      // Already approved, or waiting with this email: nothing to send.
      if (state === 'approved' || (state === 'pending' && record.email === email)) return reply_(record);
    }
    if (!allow_('mail:codes', 60, 86400) || MailApp.getRemainingDailyQuota() < 5) return {ok: false, error: 'busy'};
    if (!row) {
      // Appended with its id in it: a row of empty cells would not count as the last row.
      var fresh = new Array(COLUMNS).fill('');
      fresh[COL.device - 1] = device;
      fresh[COL.secretHash - 1] = hash;
      sheet.appendRow(fresh);
      row = findRow_(sheet, device);
    }
    var code = code_();
    MailApp.sendEmail({
      to: email,
      subject: 'Mã xác minh MSTrans: ' + code,
      body: 'Chào ' + name + ',\n\nMã xác minh để xin quyền dùng MSTrans: ' + code + '\n' +
        'Mã dùng được trong ' + CODE_MINUTES + ' phút. Nhập mã vào app MSTrans, rồi chờ chủ app duyệt.\n\n' +
        'Nếu bạn không xin quyền dùng MSTrans, cứ bỏ qua email này.',
      name: 'MSTrans',
    });
    sheet.getRange(row, COL.name).setValue(cell_(name));
    sheet.getRange(row, COL.email).setValue(cell_(email));
    sheet.getRange(row, COL.status).setValue(STATUS.verify);
    sheet.getRange(row, COL.phone).setValue(cell_(text_(b.platform, 80)));
    sheet.getRange(row, COL.app).setValue(cell_(text_(b.app, 20)));
    sheet.getRange(row, COL.asked).setValue(new Date());
    sheet.getRange(row, COL.decided).setValue('');
    sheet.getRange(row, COL.codeHash).setValue(sha256_(device + ':' + code));
    sheet.getRange(row, COL.codeUntil).setValue(Date.now() + CODE_MINUTES * 60000);
    sheet.getRange(row, COL.tries).setValue(0);
    sheet.getRange(row, COL.token).setValue('');
    return {ok: true, status: 'verify', email: email};
  });
}

function verify_(b) {
  var device = deviceId_(b.device), secret = secret_(b.secret);
  var code = String(b.code || '').replace(/\s/g, '');
  if (!device || !secret) return {ok: false, error: 'bad_request'};
  if (!/^\d{6}$/.test(code)) return {ok: false, error: 'wrong_code', left: null};
  return withLock_(function () {
    var sheet = devicesSheet_();
    var row = findRow_(sheet, device);
    if (!row) return {ok: true, status: 'unknown'};
    var record = read_(sheet, row);
    if (record.secretHash !== sha256_(secret)) return {ok: false, error: 'not_yours'};
    if (stateOf_(record.status) !== 'verify') return reply_(record);
    var tries = Number(record.tries) || 0;
    if (tries >= CODE_TRIES || !record.codeHash) return {ok: false, error: 'too_many_tries'};
    if (Date.now() > Number(record.codeUntil)) return {ok: false, error: 'code_expired'};
    if (!same_(sha256_(device + ':' + code), record.codeHash)) {
      sheet.getRange(row, COL.tries).setValue(tries + 1);
      return {ok: false, error: tries + 1 >= CODE_TRIES ? 'too_many_tries' : 'wrong_code', left: CODE_TRIES - tries - 1};
    }
    var token = Utilities.getUuid().replace(/-/g, '') + Utilities.getUuid().replace(/-/g, '');
    sheet.getRange(row, COL.status).setValue(STATUS.pending);
    sheet.getRange(row, COL.codeHash).setValue('');
    sheet.getRange(row, COL.codeUntil).setValue('');
    sheet.getRange(row, COL.tries).setValue('');
    sheet.getRange(row, COL.token).setValue(token);
    record.status = STATUS.pending;
    tellOwner_(record, device, token);
    return reply_(record);
  });
}

function status_(b) {
  var device = deviceId_(b.device), secret = secret_(b.secret);
  if (!device || !secret) return {ok: false, error: 'bad_request'};
  var sheet = devicesSheet_();
  var row = findRow_(sheet, device);
  if (!row) return {ok: true, status: 'unknown'};
  var record = read_(sheet, row);
  if (record.secretHash !== sha256_(secret)) return {ok: false, error: 'not_yours'};
  // When it last asked, at most every 10 minutes (a write to the Sheet each time is slow).
  if (allow_('checked:' + device, 1, 600)) {
    sheet.getRange(row, COL.checked).setValue(new Date());
    var app = text_(b.app, 20);
    if (app) sheet.getRange(row, COL.app).setValue(cell_(app));
  }
  return reply_(record);
}

/** What the app is told about its phone; the keys only to an approved one. */
function reply_(record) {
  var state = stateOf_(record.status);
  var out = {ok: true, status: state, name: String(record.name || ''), email: String(record.email || '')};
  if (state === 'approved') {
    var settings = settings_();
    var days = Math.round(Number(settings[SETTING.days]));
    out.leaseDays = days >= 1 && days <= 30 ? days : 3;
    out.keys = {
      openai: String(settings[SETTING.openai] || '').trim(),
      soniox: String(settings[SETTING.soniox] || '').trim(),
      google: String(settings[SETTING.google] || '').trim(),
    };
  }
  return out;
}

function tellOwner_(record, device, token) {
  var owner = String(settings_()[SETTING.owner] || '').trim() || Session.getEffectiveUser().getEmail();
  if (!owner || MailApp.getRemainingDailyQuota() < 1) return;
  var link = ScriptApp.getService().getUrl() + '?review=' + encodeURIComponent(device) + '&t=' + token;
  var sheetUrl = SpreadsheetApp.getActive().getUrl();
  var lines = [
    ['Tên', record.name], ['Email (đã xác minh)', record.email], ['Máy', record.phone], ['Phiên bản app', record.app],
  ];
  var html = '<p><b>' + esc_(record.name) + '</b> xin quyền dùng MSTrans.</p><table cellpadding="4">' +
    lines.map(function (l) { return '<tr><td>' + esc_(l[0]) + '</td><td><b>' + esc_(l[1]) + '</b></td></tr>'; }).join('') +
    '</table><p><a href="' + esc_(link) + '" style="display:inline-block;padding:10px 18px;background:#1d7a46;color:#fff;' +
    'border-radius:8px;text-decoration:none">Xem và duyệt</a></p>' +
    '<p>Hoặc mở <a href="' + esc_(sheetUrl) + '">Sheet MSTrans</a> và đổi ô Trạng thái. Sau này muốn thu hồi, mở lại link ' +
    'trên hoặc đổi Trạng thái thành “Thu hồi”.</p><p>Không biết người này thì bấm Từ chối.</p>';
  MailApp.sendEmail({
    to: owner,
    subject: 'MSTrans: ' + record.name + ' xin quyền dùng app',
    body: record.name + ' (' + record.email + ', ' + record.phone + ') xin quyền dùng MSTrans.\n\nXem và duyệt: ' + link +
      '\n\nHoặc mở Sheet MSTrans và đổi ô Trạng thái: ' + sheetUrl,
    htmlBody: html,
    name: 'MSTrans',
  });
}

// The review page

function reviewHtml_(record, device, token) {
  var state = stateOf_(record.status);
  var buttons = {
    verify: [['approve', 'Duyệt'], ['reject', 'Từ chối']],
    pending: [['approve', 'Duyệt'], ['reject', 'Từ chối']],
    approved: [['revoke', 'Thu hồi quyền']],
    rejected: [['approve', 'Duyệt lại']],
    revoked: [['approve', 'Cấp lại quyền']],
  }[state] || [['approve', 'Duyệt'], ['reject', 'Từ chối']];
  var rows = [['Tên', record.name], ['Email', record.email], ['Máy', record.phone], ['Phiên bản app', record.app],
    ['Trạng thái', record.status]];
  return '<style>body{font:16px -apple-system,Roboto,sans-serif;margin:24px;max-width:520px}td{padding:6px 10px 6px 0}' +
    'button{font-size:17px;padding:12px 20px;margin:12px 10px 0 0;border:0;border-radius:10px;color:#fff;background:#1d7a46}' +
    'button.no{background:#b3261e}#done{margin-top:16px;font-weight:600}</style>' +
    '<h2>Quyền dùng MSTrans</h2><table>' +
    rows.map(function (r) { return '<tr><td>' + esc_(r[0]) + '</td><td><b id="' + (r[0] === 'Trạng thái' ? 'state' : '') + '">' +
      esc_(r[1]) + '</b></td></tr>'; }).join('') + '</table><div id="buttons">' +
    buttons.map(function (b) {
      return '<button class="' + (b[0] === 'approve' ? '' : 'no') + '" onclick="go(\'' + b[0] + '\')">' + esc_(b[1]) + '</button>';
    }).join('') + '</div><div id="done"></div>' +
    '<script>var device=' + JSON.stringify(device) + ',token=' + JSON.stringify(token) + ';' +
    'function go(what){document.getElementById("buttons").style.display="none";' +
    'document.getElementById("done").textContent="Đang lưu…";' +
    'google.script.run.withSuccessHandler(function(s){document.getElementById("state").textContent=s;' +
    'document.getElementById("done").textContent="Đã lưu: "+s+". App sẽ đổi theo trong vài phút (khi mở app).";})' +
    '.withFailureHandler(function(e){document.getElementById("done").textContent="Lỗi: "+e.message;' +
    'document.getElementById("buttons").style.display="block";}).decide(device,token,what);}</script>';
}

function page_(title, body) {
  return HtmlService.createHtmlOutput(body).setTitle(title).addMetaTag('viewport', 'width=device-width, initial-scale=1');
}

// The Sheet

function devicesSheet_() {
  var book = SpreadsheetApp.getActive();
  var sheet = book.getSheetByName(DEVICES);
  if (sheet) return sheet;
  sheet = book.insertSheet(DEVICES, 0);
  sheet.getRange(1, 1, 1, COLUMNS).setValues([HEADERS]).setFontWeight('bold');
  sheet.setFrozenRows(1);
  sheet.hideColumns(COL.device, COLUMNS - COL.device + 1);
  var statuses = [STATUS.verify, STATUS.pending, STATUS.approved, STATUS.rejected, STATUS.revoked];
  sheet.getRange(2, COL.status, sheet.getMaxRows() - 1, 1).setDataValidation(
    SpreadsheetApp.newDataValidation().requireValueInList(statuses, true).setAllowInvalid(false).build());
  return sheet;
}

function settingsSheet_() {
  var book = SpreadsheetApp.getActive();
  var sheet = book.getSheetByName(SETTINGS);
  if (!sheet) sheet = book.insertSheet(SETTINGS);
  var have = settings_(sheet);
  var defaults = [
    [SETTING.owner, Session.getEffectiveUser().getEmail()],
    [SETTING.openai, ''], [SETTING.soniox, ''], [SETTING.google, ''],
    [SETTING.days, 3],
  ];
  defaults.forEach(function (d) {
    if (!(d[0] in have)) sheet.appendRow(d);
  });
  return sheet;
}

/** The Cài đặt sheet's values by label. */
function settings_(sheet) {
  sheet = sheet || SpreadsheetApp.getActive().getSheetByName(SETTINGS);
  var out = {};
  if (!sheet || sheet.getLastRow() < 1) return out;
  sheet.getRange(1, 1, sheet.getLastRow(), 2).getValues().forEach(function (r) {
    var label = String(r[0]).trim();
    if (label) out[label] = r[1];
  });
  return out;
}

function findRow_(sheet, device) {
  var last = sheet.getLastRow();
  if (last < 2) return 0;
  var ids = sheet.getRange(2, COL.device, last - 1, 1).getValues();
  for (var i = 0; i < ids.length; i++) if (String(ids[i][0]) === device) return i + 2;
  return 0;
}

function read_(sheet, row) {
  var v = sheet.getRange(row, 1, 1, COLUMNS).getValues()[0];
  var out = {};
  Object.keys(COL).forEach(function (k) { out[k] = v[COL[k] - 1]; });
  out.name = String(out.name);
  out.email = String(out.email).toLowerCase();
  out.phone = String(out.phone);
  out.app = String(out.app);
  out.secretHash = String(out.secretHash);
  out.codeHash = String(out.codeHash);
  out.token = String(out.token);
  return out;
}

function findWithToken_(device, token) {
  if (!deviceId_(device) || !/^[0-9a-f]{64}$/.test(token)) return null;
  var sheet = devicesSheet_();
  var row = findRow_(sheet, device);
  if (!row) return null;
  var record = read_(sheet, row);
  if (!record.token || !same_(record.token, token)) return null;
  return {sheet: sheet, row: row, record: record};
}

/** What the owner set, read loosely (a cell typed by hand). */
function stateOf_(value) {
  var s = String(value || '').normalize('NFC').trim().toLowerCase();
  if (!s) return 'verify';
  if (s.indexOf('thu hồi') >= 0 || s.indexOf('thu hoi') >= 0) return 'revoked';
  if (s.indexOf('từ chối') >= 0 || s.indexOf('tu choi') >= 0) return 'rejected';
  if (s.indexOf('xác minh') >= 0 || s.indexOf('xac minh') >= 0) return 'verify';
  if (s.indexOf('chờ') >= 0 || s.indexOf('cho duyet') >= 0) return 'pending';
  if (s.indexOf('duyệt') >= 0 || s.indexOf('duyet') >= 0) return 'approved';
  return 'rejected';
}

// Small helpers

function json_(object) {
  return ContentService.createTextOutput(JSON.stringify(object)).setMimeType(ContentService.MimeType.JSON);
}

function withLock_(work) {
  var lock = LockService.getScriptLock();
  lock.waitLock(20000);
  try {
    return work();
  } finally {
    lock.releaseLock();
  }
}

/** At most `limit` times in `seconds` for `key` (CacheService: a few hours at most, which is enough). */
function allow_(key, limit, seconds) {
  var cache = CacheService.getScriptCache();
  var k = 'n:' + sha256_(key).slice(0, 40);
  var n = Number(cache.get(k) || 0);
  if (n >= limit) return false;
  cache.put(k, String(n + 1), Math.min(seconds, 21600));
  return true;
}

function sha256_(text) {
  return Utilities.computeDigest(Utilities.DigestAlgorithm.SHA_256, String(text), Utilities.Charset.UTF_8)
    .map(function (b) { return ('0' + (b & 255).toString(16)).slice(-2); }).join('');
}

/** Compared without stopping at the first difference. */
function same_(a, b) {
  a = String(a); b = String(b);
  if (a.length !== b.length) return false;
  var d = 0;
  for (var i = 0; i < a.length; i++) d |= a.charCodeAt(i) ^ b.charCodeAt(i);
  return d === 0;
}

/** Six random digits (from a random UUID). */
function code_() {
  var n = parseInt(Utilities.getUuid().replace(/-/g, '').slice(0, 12), 16) % 1000000;
  return ('00000' + n).slice(-6);
}

function deviceId_(value) {
  var s = String(value || '');
  return /^[A-Za-z0-9-]{16,64}$/.test(s) ? s : '';
}

function secret_(value) {
  var s = String(value || '');
  return /^[A-Za-z0-9_-]{32,128}$/.test(s) ? s : '';
}

function email_(value) {
  var s = String(value || '').trim().toLowerCase();
  return s.length <= 254 && /^[^\s@"'<>(),;:\\]+@[a-z0-9.-]+\.[a-z]{2,}$/.test(s) ? s : '';
}

/** Text typed in the app: one line, no control characters, at most `max` characters. */
function text_(value, max) {
  return String(value == null ? '' : value).replace(/[\u0000-\u001f\u007f-\u009f]/g, ' ').replace(/\s+/g, ' ').trim().slice(0, max);
}

/** Never a formula in the Sheet: text that starts like one is kept as text. */
function cell_(text) {
  return /^[=+\-@]/.test(text) ? "'" + text : text;
}

function esc_(value) {
  return String(value == null ? '' : value).replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;').replace(/'/g, '&#39;');
}
