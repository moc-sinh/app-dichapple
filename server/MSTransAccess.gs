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
 * Or, quicker, an invite code (`redeem`): the owner makes one in the Sheet (MSTrans › Tạo mã mời…),
 * sends it by Zalo, and the phone that types it is approved at once, under the name the owner gave.
 *
 * Each phone has its own random id and secret (only the secret's hash is kept here): knowing this
 * web app's address is not enough to pass for a phone. Functions ending in "_" cannot be called
 * from a page (google.script.run); the others are this web app's doors and check what they are given.
 */

var DEVICES = 'Thiết bị';
var SETTINGS = 'Cài đặt';
var INVITES = 'Mã mời';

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

/** The Mã mời sheet's columns. The owner deletes a row to cancel a code, or changes Số máy / Hết hạn. */
var ICOL = {name: 1, code: 2, devices: 3, used: 4, until: 5, made: 6, message: 7};
var INVITE_HEADERS = ['Tên', 'Mã mời', 'Số máy', 'Đã dùng', 'Hết hạn', 'Ngày tạo', 'Tin nhắn gửi'];
/** No 0/O, no 1/I: 32 letters and digits, 8 of them (about a million million codes). */
var INVITE_LETTERS = '23456789ABCDEFGHJKLMNPQRSTUVWXYZ';
var INVITE_DAYS = 7;
var INVITE_MAX_DEVICES = 20;
/** Guesses: per phone an hour, and wrong codes for the whole server (CacheService keeps 6 hours at most). */
var REDEEM_PER_HOUR = 10;
var WRONG_CODES = 300;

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
    if (body.action === 'admin') return json_(admin_(body));
    if (body.action === 'status') return json_(status_(body));
    if (body.action === 'redeem') return json_(redeem_(body));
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

/** The Sheet opened: the MSTrans menu (a simple trigger, nothing else done here). */
function onOpen() {
  SpreadsheetApp.getUi().createMenu('MSTrans').addItem('Tạo mã mời…', 'showInviteDialog').addToUi();
}

/** MSTrans › Tạo mã mời…: only inside the Sheet (getUi throws anywhere else). */
function showInviteDialog() {
  var ui = SpreadsheetApp.getUi();
  ui.showModalDialog(HtmlService.createHtmlOutput(inviteDialogHtml_()).setWidth(440).setHeight(420), 'Tạo mã mời');
}

/**
 * The dialog's button (google.script.run): a new code for `name`, good for `devices` phones. The review
 * page of the public web app could call it too, so it runs only for the script's owner himself: a
 * visitor of the web app is nobody (an empty active user), another editor of the Sheet is someone else.
 */
function createInvite(name, devices) {
  var me = String(Session.getEffectiveUser().getEmail() || '').toLowerCase();
  var active = String(Session.getActiveUser().getEmail() || '').toLowerCase();
  if (!active || active !== me) throw new Error('Chỉ chủ app tạo được mã mời, từ Sheet MSTrans.');
  name = text_(name, 60);
  if (!name) throw new Error('Nhập tên người được mời.');
  var count = Number(devices);
  if (!(count >= 1 && count <= INVITE_MAX_DEVICES && Math.round(count) === count)) {
    throw new Error('Số máy từ 1 đến ' + INVITE_MAX_DEVICES + '.');
  }
  return withLock_(function () {
    var sheet = invitesSheet_();
    var taken = {};
    invites_(sheet).forEach(function (i) { taken[i.code] = true; });
    var code;
    do { code = newInvite_(); } while (taken[code]);
    var until = new Date(Date.now() + INVITE_DAYS * 86400000);
    var day = Utilities.formatDate(until, SpreadsheetApp.getActive().getSpreadsheetTimeZone(), 'dd/MM/yyyy');
    var message = 'Chào ' + name + ', đây là mã mở khoá MSTrans của bạn: ' + code + '\n' +
      'Mở app MSTrans, dán mã vào ô Mã mời rồi bấm Mở khoá. Mã dùng được đến ' + day + '.';
    sheet.appendRow([cell_(name), code, count, 0, until, new Date(), message]);
    return {code: code, name: name, devices: count, until: day, message: message};
  });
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

/**
 * An invite code typed in the app: the phone is approved at once, under the invite's name. The same
 * phone again with the same code uses nothing more; a phone revoked or refused is let in by a new code
 * (the owner invited it again).
 */
function redeem_(b) {
  var device = deviceId_(b.device), secret = secret_(b.secret);
  if (!device || !secret) return {ok: false, error: 'bad_request'};
  var code = inviteCode_(b.code);
  if (!code) return {ok: false, error: 'bad_code'};
  if (!allow_('redeem:' + device, REDEEM_PER_HOUR, 3600) || hits_('redeem:wrong') >= WRONG_CODES) {
    return {ok: false, error: 'too_many_codes'};
  }
  return withLock_(function () {
    var invites = invitesSheet_();
    var invite = invites_(invites).filter(function (i) { return i.code === code; })[0];
    if (!invite) {
      allow_('redeem:wrong', WRONG_CODES, 86400);
      return {ok: false, error: 'unknown_code'};
    }
    if (invite.until && new Date(invite.until).getTime() < Date.now()) return {ok: false, error: 'invite_expired'};
    var sheet = devicesSheet_();
    var row = findRow_(sheet, device);
    var hash = sha256_(secret);
    if (row) {
      var record = read_(sheet, row);
      if (record.secretHash !== hash) return {ok: false, error: 'not_yours'};
      if (stateOf_(record.status) === 'approved' && String(record.note).indexOf(code) >= 0) return reply_(record);
    }
    if (invite.used >= invite.devices) return {ok: false, error: 'invite_used_up', devices: invite.devices};
    if (!row) {
      var fresh = new Array(COLUMNS).fill('');
      fresh[COL.device - 1] = device;
      fresh[COL.secretHash - 1] = hash;
      sheet.appendRow(fresh);
      row = findRow_(sheet, device);
    }
    var token = Utilities.getUuid().replace(/-/g, '') + Utilities.getUuid().replace(/-/g, '');
    var platform = text_(b.platform, 80);
    sheet.getRange(row, COL.name).setValue(cell_(invite.name));
    sheet.getRange(row, COL.status).setValue(STATUS.approved);
    sheet.getRange(row, COL.phone).setValue(cell_(platform));
    sheet.getRange(row, COL.asked).setValue(new Date());
    sheet.getRange(row, COL.decided).setValue(new Date());
    sheet.getRange(row, COL.app).setValue(cell_(text_(b.app, 20)));
    sheet.getRange(row, COL.note).setValue('Mã mời ' + code);
    sheet.getRange(row, COL.codeHash).setValue('');
    sheet.getRange(row, COL.codeUntil).setValue('');
    sheet.getRange(row, COL.tries).setValue('');
    sheet.getRange(row, COL.token).setValue(token);
    invites.getRange(invite.row, ICOL.used).setValue(invite.used + 1);
    var approved = read_(sheet, row);
    try {
      tellOwnerInvite_(approved, device, token);
    } catch (err) {
      // Out of email for the day: the phone is in all the same.
      console.error(err && err.stack || err);
    }
    return reply_(approved);
  });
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

/** "Lan vừa mở khoá": who, on which device, and a button to take it back. */
function tellOwnerInvite_(record, device, token) {
  var owner = String(settings_()[SETTING.owner] || '').trim() || Session.getEffectiveUser().getEmail();
  if (!owner || MailApp.getRemainingDailyQuota() < 1) return;
  var link = ScriptApp.getService().getUrl() + '?review=' + encodeURIComponent(device) + '&t=' + token;
  var html = '<p><b>' + esc_(record.name) + '</b> vừa mở khoá MSTrans bằng mã mời, trên <b>' + esc_(record.phone) +
    '</b>.</p><p><a href="' + esc_(link) + '" style="display:inline-block;padding:10px 18px;background:#ffffff;color:#9B3426;' +
    'border:1px solid #E4DED2;border-radius:8px;text-decoration:none">Thu hồi</a></p>' +
    '<p style="color:#6B655B">Không cần làm gì nếu đúng là người bạn đã mời.</p>';
  MailApp.sendEmail({
    to: owner,
    subject: 'MSTrans: ' + record.name + ' vừa mở khoá app bằng mã mời',
    body: record.name + ' vừa mở khoá MSTrans bằng mã mời, trên ' + record.phone + '.\n\nThu hồi: ' + link +
      '\n\nKhông cần làm gì nếu đúng là người bạn đã mời.',
    htmlBody: html,
    name: 'MSTrans',
  });
}

/** The Tạo mã mời dialog, in MSTrans's quiet colors: a name, how many devices, then the code to send. */
function inviteDialogHtml_() {
  return '<style>' +
    'body{margin:0;padding:18px 20px;background:#F7F4EE;color:#1F1E1B;font:14px/1.45 "Segoe UI",-apple-system,Roboto,sans-serif}' +
    'label{display:block;margin:12px 0 5px;font-size:12px;font-weight:600;color:#6B655B}' +
    'input,textarea{box-sizing:border-box;width:100%;padding:9px 11px;border:1px solid #BFBAB3;border-radius:8px;background:#fff;' +
    'color:#1F1E1B;font:inherit}input:focus,textarea:focus{outline:none;border-color:#1F5A43}' +
    'button{margin-top:16px;padding:9px 18px;border-radius:10px;font:600 13px inherit;cursor:pointer;border:1px solid #E4DED2;' +
    'background:#fff;color:#1F1E1B}button.main{background:#1F5A43;border-color:#1F5A43;color:#fff}button.main:hover{background:#194B38}' +
    'button:disabled{opacity:.45;cursor:default}.code{margin:6px 0 2px;font:600 26px/1.2 Consolas,"Cascadia Mono",monospace;' +
    'letter-spacing:.06em;color:#1F5A43}.note{color:#6B655B;font-size:12.5px}.err{margin-top:12px;padding:8px 10px;border-radius:8px;' +
    'background:#F6E4DF;color:#9B3426;display:none}textarea{height:92px;resize:none}</style>' +
    '<div id="ask"><div class="note">Người được mời dán mã vào app là dùng được ngay, không cần Gmail.</div>' +
    '<label for="name">Tên người được mời</label><input id="name" maxlength="60" placeholder="Vd: Lan – kho" autofocus>' +
    '<label for="devices">Số máy được dùng</label><input id="devices" type="number" min="1" max="' + INVITE_MAX_DEVICES +
    '" value="1">' +
    '<button class="main" id="make" onclick="make()">Tạo mã</button><div class="err" id="err"></div></div>' +
    '<div id="done" style="display:none"><div class="note">Mã mời của <b id="who"></b></div><div class="code" id="code"></div>' +
    '<div class="note" id="until"></div><label for="msg">Tin nhắn gửi qua Zalo</label><textarea id="msg" readonly></textarea>' +
    '<button class="main" id="copy" onclick="copy()">Chép tin nhắn</button> ' +
    '<button onclick="google.script.host.close()">Đóng</button></div>' +
    '<script>function $(i){return document.getElementById(i)}' +
    'function make(){var b=$("make");b.disabled=true;$("err").style.display="none";' +
    'google.script.run.withSuccessHandler(function(r){$("ask").style.display="none";$("done").style.display="block";' +
    '$("who").textContent=r.name;$("code").textContent=r.code;$("until").textContent="Dùng được cho "+r.devices+' +
    '" máy, đến "+r.until+". Đã ghi vào sheet Mã mời: xoá dòng là huỷ mã.";$("msg").value=r.message;})' +
    '.withFailureHandler(function(e){b.disabled=false;$("err").textContent=e.message;$("err").style.display="block";})' +
    '.createInvite($("name").value,Number($("devices").value));}' +
    'function copy(){var t=$("msg");t.select();var ok=false;try{ok=document.execCommand("copy")}catch(e){}' +
    '$("copy").textContent=ok?"Đã chép":"Bấm Ctrl+C để chép";}' +
    '$("name").addEventListener("keydown",function(e){if(e.key==="Enter")make()});</script>';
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

function invitesSheet_() {
  var book = SpreadsheetApp.getActive();
  var sheet = book.getSheetByName(INVITES);
  if (sheet) return sheet;
  sheet = book.insertSheet(INVITES);
  sheet.getRange(1, 1, 1, INVITE_HEADERS.length).setValues([INVITE_HEADERS]).setFontWeight('bold');
  sheet.setFrozenRows(1);
  return sheet;
}

/** The codes in the Mã mời sheet, read loosely (cells the owner may have typed in). */
function invites_(sheet) {
  var last = sheet.getLastRow();
  if (last < 2) return [];
  return sheet.getRange(2, 1, last - 1, INVITE_HEADERS.length).getValues().map(function (v, i) {
    var devices = Math.round(Number(v[ICOL.devices - 1]));
    return {
      row: i + 2,
      name: String(v[ICOL.name - 1]),
      code: inviteCode_(v[ICOL.code - 1]),
      devices: devices >= 1 ? devices : 1,
      used: Math.max(0, Math.round(Number(v[ICOL.used - 1])) || 0),
      until: v[ICOL.until - 1] || null,
    };
  }).filter(function (i) { return i.code; });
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

/** How many times `key` has counted, without counting it. */
function hits_(key) {
  return Number(CacheService.getScriptCache().get('n:' + sha256_(key).slice(0, 40)) || 0);
}

/** A new invite code, MS-XXXX-XXXX: each letter from one byte of a hash of two random UUIDs (256 = 8 × 32). */
function newInvite_() {
  var hex = sha256_(Utilities.getUuid() + Utilities.getUuid());
  var out = '';
  for (var i = 0; i < 8; i++) out += INVITE_LETTERS.charAt(parseInt(hex.substr(i * 2, 2), 16) % 32);
  return 'MS-' + out.slice(0, 4) + '-' + out.slice(4);
}

/**
 * The code in what was typed or pasted (a whole Zalo message too): MS-XXXX-XXXX, or '' when there is none.
 * Case, spaces and dashes do not matter, nor a missing "MS".
 */
function inviteCode_(value) {
  var text = String(value == null ? '' : value).toUpperCase();
  var found = /MS[\s-]*([2-9A-HJ-NP-Z]{4})[\s-]*([2-9A-HJ-NP-Z]{4})(?![0-9A-Z])/.exec(text);
  var letters = found ? found[1] + found[2] : text.replace(/[^0-9A-Z]/g, '');
  if (!found && letters.length === 10 && letters.slice(0, 2) === 'MS') letters = letters.slice(2);
  if (!/^[2-9A-HJ-NP-Z]{8}$/.test(letters)) return '';
  return 'MS-' + letters.slice(0, 4) + '-' + letters.slice(4);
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

/** Direct approval for the owner's phone. No administrative operations are exposed to the app.
 * ADMIN_V1 is a private Script Property: random hex salt + ':' + SHA256(salt + ':' + proof).
 * The PIN and verifier are never part of this project, its Sheet, response or logs.
 */
function admin_(b) {
  var device = deviceId_(b.device), secret = secret_(b.secret);
  if (!device || !secret || typeof b.proof !== 'string' || !/^[a-f0-9]{64}$/.test(b.proof)) {
    return {ok: false, error: 'bad_request'};
  }
  return withLock_(function () {
    var props = PropertiesService.getScriptProperties();
    var config = props.getProperty('ADMIN_V1') || '';
    if (!/^[a-f0-9]{32}:[a-f0-9]{64}$/.test(config)) return {ok: false, error: 'admin_disabled'};
    var now = Date.now();
    var attempts = JSON.parse(props.getProperty('ADMIN_FAILURES') || '[]').filter(function (a) {
      return a.time > now - 3600000;
    });
    var id = sha256_(device);
    if (attempts.length >= 20 || attempts.filter(function (a) {
      return a.id === id && a.time > now - 900000;
    }).length >= 5) return {ok: false, error: 'admin_wait'};
    if (!same_(config.slice(33), sha256_(config.slice(0, 33) + b.proof))) {
      attempts.push({id: id, time: now});
      props.setProperty('ADMIN_FAILURES', JSON.stringify(attempts));
      return {ok: false, error: 'admin_wrong'};
    }
    var sheet = devicesSheet_(), row = findRow_(sheet, device), hash = sha256_(secret);
    if (row) {
      var old = read_(sheet, row);
      if (!same_(old.secretHash, hash)) return {ok: false, error: 'not_yours'};
      var state = stateOf_(old.status);
      if (state === 'revoked' || state === 'rejected') return {ok: false, error: 'admin_revoked'};
      if (state === 'approved') return reply_(old);
    }
    var values = new Array(COLUMNS).fill('');
    values[COL.device - 1] = device;
    values[COL.secretHash - 1] = hash;
    values[COL.name - 1] = 'Quản trị';
    values[COL.phone - 1] = cell_(text_(b.platform, 80));
    values[COL.app - 1] = cell_(text_(b.app, 20));
    values[COL.note - 1] = 'Mở bằng mã quản trị';
    values[COL.status - 1] = STATUS.approved;
    values[COL.asked - 1] = values[COL.decided - 1] = new Date();
    values[COL.token - 1] = (Utilities.getUuid() + Utilities.getUuid()).replace(/-/g, '');
    if (row) sheet.getRange(row, 1, 1, COLUMNS).setValues([values]);
    else sheet.appendRow(values);
    return reply_(read_(sheet, row || findRow_(sheet, device)));
  });
}
