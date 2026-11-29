const CONFIG = {
  RAW_RETENTION_DAYS: 30,
  FUTURE_TOLERANCE_MS: 60 * 60 * 1000,
  BATCH_ID_RETENTION_DAYS: 30,
  EXPORT_RETENTION_DAYS: 30,
  AGGREGATE_RETENTION_DAYS: 183,
  AGGREGATE_MIN_SESSIONS: 10,
  REQUEST_DEADLINE_DAYS: 30,
  REQUEST_DEADLINE_WARNING_DAYS: 7,
  LOCK_TIMEOUT_MS: 30000,
  MAINTENANCE_HOUR_UTC: 3,
  CATEGORIES: ['diagnostics', 'gamedata'],
  LOGS_SHEET: 'Logs',
};

const SHEETS = {
  consents: {
    name: 'Consents',
    header: ['receivedAt', 'requestId', 'category', 'consentId', 'verifier', 'state', 'noticeVersion', 'noticeHash',
      'implementationVersion', 'receiptId', 'decidedAt', 'build'],
  },
  revocations: {
    name: 'Revocations',
    header: ['receivedAt', 'requestId', 'category', 'consentId', 'deleteData', 'verified', 'decidedAt', 'build'],
  },
  requests: {
    name: 'DataRequests',
    header: ['receivedAt', 'requestId', 'requestType', 'verifiedConsentIds', 'unverifiedConsentIds', 'status',
      'deadline', 'exportFileId', 'processedAt', 'notes'],
  },
  deletions: {
    name: 'Deletions',
    header: ['deletedAt', 'consentId', 'reason', 'rows'],
  },
  registry: {
    name: 'Registry',
    header: ['day', 'spreadsheetId', 'createdAt', 'aggregatedAt'],
  },
  batchIds: {
    name: 'BatchIds',
    header: ['batchId', 'receivedAt'],
  },
  aggregates: {
    name: 'Aggregates',
    header: ['day', 'build', 'category', 'kind', 'entries', 'sessions'],
  },
};

const LOG_HEADER = ['receivedAt', 'sessionId', 'build', 'timeUtc', 'type', 'message', 'stack', 'code', 'exception',
  'category', 'consentId', 'consentVersion', 'batchId'];

const LOG_COLUMN = {
  sessionId: 1,
  build: 2,
  timeUtc: 3,
  type: 4,
  message: 5,
  code: 7,
  exception: 8,
  category: 9,
  consentId: 10,
};

const DAY_MS = 24 * 60 * 60 * 1000;

function setup() {
  const props = PropertiesService.getScriptProperties();

  if (!props.getProperty('TOKEN')) {
    throw new Error('Set the TOKEN script property to the token of FeedbackServiceConfig first.');
  }

  let mainId = props.getProperty('MAIN_SPREADSHEET_ID');
  if (!mainId) {
    mainId = SpreadsheetApp.create('Feedback main').getId();
    props.setProperty('MAIN_SPREADSHEET_ID', mainId);
  }

  Object.keys(SHEETS).forEach(key => getMainSheet(SHEETS[key]));

  if (!props.getProperty('DATA_FOLDER_ID')) {
    props.setProperty('DATA_FOLDER_ID', DriveApp.createFolder('Feedback data').getId());
  }

  if (!props.getProperty('EXPORT_FOLDER_ID')) {
    props.setProperty('EXPORT_FOLDER_ID', DriveApp.createFolder('Feedback exports').getId());
  }

  ScriptApp.getProjectTriggers()
    .filter(trigger => trigger.getHandlerFunction() === 'dailyMaintenance')
    .forEach(trigger => ScriptApp.deleteTrigger(trigger));

  ScriptApp.newTrigger('dailyMaintenance')
    .timeBased()
    .everyDays(1)
    .atHour(CONFIG.MAINTENANCE_HOUR_UTC)
    .inTimezone('Etc/UTC')
    .create();

  Logger.log('Main spreadsheet: ' + SpreadsheetApp.openById(mainId).getUrl());
}

function doPost(e) {
  let body;

  try {
    body = JSON.parse(e.postData.contents);
  } catch (err) {
    return respond(false, 'bad_json');
  }

  if (!body || body.token !== getProp('TOKEN')) return respond(false, 'unauthorized');

  const lock = LockService.getScriptLock();
  if (!lock.tryLock(CONFIG.LOCK_TIMEOUT_MS)) return respond(false, 'busy');

  try {
    return body.requestType ? handleRequest(body) : handleBatch(body);
  } catch (err) {
    console.error('doPost failed: ' + err.name + ' ' + err.message);
    return respond(false, 'internal');
  } finally {
    lock.releaseLock();
  }
}

function handleBatch(batch) {
  if (CONFIG.CATEGORIES.indexOf(batch.category) < 0 || !batch.consentId || !Array.isArray(batch.logs)) {
    return respond(false, 'bad_batch');
  }

  if (isRevoked(batch.consentId)) return respond(false, 'consent_revoked');
  if (!findConsent(batch.consentId)) return respond(false, 'consent_unknown');
  if (batch.batchId && hasValueInColumn(getMainSheet(SHEETS.batchIds), 1, batch.batchId)) return respond(true);

  const now = new Date();
  const receivedAt = iso(now);
  const rowsByDay = {};

  batch.logs.forEach(entry => {
    if (!entry) return;

    const time = parseTime(entry.timeUtc);
    if (!time || now - time > CONFIG.RAW_RETENTION_DAYS * DAY_MS || time - now > CONFIG.FUTURE_TOLERANCE_MS) return;
    if (entry.consentId && entry.consentId !== batch.consentId) return;

    const day = dayKey(time);
    (rowsByDay[day] = rowsByDay[day] || []).push([
      receivedAt,
      safe(batch.sessionId),
      safe(batch.build),
      safe(entry.timeUtc),
      safe(entry.type),
      safe(entry.message),
      safe(entry.stack),
      safe(entry.code),
      safe(entry.exception),
      batch.category,
      batch.consentId,
      Number(batch.consentVersion) || 0,
      safe(batch.batchId),
    ]);
  });

  Object.keys(rowsByDay).forEach(day => appendRows(getDayLogSheet(day), rowsByDay[day]));

  if (batch.batchId) appendRows(getMainSheet(SHEETS.batchIds), [[batch.batchId, receivedAt]]);

  return respond(true);
}

function handleRequest(request) {
  switch (request.requestType) {
    case 'consentGranted':
      return handleConsentGranted(request);

    case 'consentRevoked':
      return handleConsentRevoked(request);

    case 'dataAccessRequested':
      return handleDataRequest(request, false);

    case 'dataDeletionRequested':
      return handleDataRequest(request, true);

    default:
      return respond(false, 'bad_request');
  }
}

function handleConsentGranted(request) {
  if (CONFIG.CATEGORIES.indexOf(request.category) < 0 || !request.consentId || !request.verifier) {
    return respond(false, 'bad_request');
  }

  const sheet = getMainSheet(SHEETS.consents);
  if (hasValueInColumn(sheet, 2, request.requestId)) return respond(true);

  const receipt = request.receipt || {};

  appendRows(sheet, [[
    iso(new Date()),
    safe(request.requestId),
    request.category,
    request.consentId,
    request.verifier,
    safe(receipt.state),
    Number(receipt.noticeVersion) || 0,
    safe(receipt.noticeHash),
    safe(receipt.implementationVersion),
    safe(receipt.receiptId),
    safe(receipt.timeUtc || request.timeUtc),
    safe(request.build),
  ]]);

  return respond(true);
}

function handleConsentRevoked(request) {
  if (!request.consentId) return respond(false, 'bad_request');

  const sheet = getMainSheet(SHEETS.revocations);
  if (hasValueInColumn(sheet, 2, request.requestId)) return respond(true);

  const verified = verify(request.secret, request.consentId);

  appendRows(sheet, [[
    iso(new Date()),
    safe(request.requestId),
    safe(request.category),
    request.consentId,
    !!request.deleteData,
    verified,
    safe(request.timeUtc),
    safe(request.build),
  ]]);

  if (request.deleteData && verified) purgeConsentIds([request.consentId], 'revocation');

  return respond(true);
}

function handleDataRequest(request, isDeletion) {
  const sheet = getMainSheet(SHEETS.requests);
  if (hasValueInColumn(sheet, 2, request.requestId)) return respond(true);

  const consentIds = Array.isArray(request.consentIds) ? request.consentIds.filter(id => !!id) : [];
  const verifiedIds = consentIds.filter(id => verify(request.secret, id));
  const unverifiedIds = consentIds.filter(id => verifiedIds.indexOf(id) < 0);
  const now = new Date();

  let status = 'pending';

  if (isDeletion) {
    verifiedIds.filter(id => !isRevoked(id)).forEach(id => appendRows(getMainSheet(SHEETS.revocations), [[
      iso(now), safe(request.requestId), '', id, true, true, safe(request.timeUtc), safe(request.build),
    ]]));

    purgeConsentIds(verifiedIds, 'deletion request');
    status = unverifiedIds.length > 0 ? 'pending' : 'done';
  }

  appendRows(sheet, [[
    iso(now),
    safe(request.requestId),
    request.requestType,
    verifiedIds.join(' '),
    unverifiedIds.join(' '),
    status,
    iso(new Date(now.getTime() + CONFIG.REQUEST_DEADLINE_DAYS * DAY_MS)),
    '',
    status === 'done' ? iso(now) : '',
    '',
  ]]);

  notifyOwner(`Feedback: ${request.requestType} ${request.requestId}`,
    `Request ${request.requestId} (${request.requestType}) is received, status ${status}. ` +
    `Verified periods: ${verifiedIds.length}, unverified: ${unverifiedIds.length}. ` +
    `Deadline: ${CONFIG.REQUEST_DEADLINE_DAYS} days.`);

  return respond(true);
}

function exportDataRequest(requestId) {
  const sheet = getMainSheet(SHEETS.requests);
  const row = findRow(sheet, 2, requestId);
  if (!row) throw new Error('Request ' + requestId + ' is not found.');

  const values = sheet.getRange(row, 1, 1, SHEETS.requests.header.length).getValues()[0];
  const consentIds = String(values[3]).split(' ').filter(id => !!id);
  if (consentIds.length === 0) throw new Error('Request ' + requestId + ' has no verified periods.');

  const rows = [];

  forEachDayLogSheet((logSheet) => {
    const data = readRows(logSheet);
    data.forEach(r => { if (consentIds.indexOf(r[LOG_COLUMN.consentId]) >= 0) rows.push(r); });
  });

  const export_ = SpreadsheetApp.create('Feedback export ' + requestId);
  export_.setSpreadsheetTimeZone('Etc/UTC');

  const exportSheet = export_.getSheets()[0];
  prepareSheet(exportSheet, LOG_HEADER);
  appendRows(exportSheet, rows.map(r => r.map(safe)));

  const consentSheet = export_.insertSheet('Consents');
  const consents = readRows(getMainSheet(SHEETS.consents))
    .filter(r => consentIds.indexOf(r[3]) >= 0)
    .map(r => r.filter((_, i) => i !== 4).map(safe));
  prepareSheet(consentSheet, SHEETS.consents.header.filter((_, i) => i !== 4));
  appendRows(consentSheet, consents);

  DriveApp.getFileById(export_.getId()).moveTo(DriveApp.getFolderById(getProp('EXPORT_FOLDER_ID')));

  sheet.getRange(row, 6).setValue('exported');
  sheet.getRange(row, 8).setValue(export_.getId());
  sheet.getRange(row, 9).setValue(iso(new Date()));

  Logger.log(`Export of ${rows.length} rows: ${export_.getUrl()}`);
}

function completeDataRequest(requestId, notes) {
  const sheet = getMainSheet(SHEETS.requests);
  const row = findRow(sheet, 2, requestId);
  if (!row) throw new Error('Request ' + requestId + ' is not found.');

  sheet.getRange(row, 6).setValue('done');
  sheet.getRange(row, 9).setValue(iso(new Date()));
  if (notes) sheet.getRange(row, 10).setValue(safe(notes));
}

function deleteConsentIdsManually(consentIds, reason) {
  purgeConsentIds(consentIds, reason || 'manual');
}

function reapplyDeletions() {
  const ids = readRows(getMainSheet(SHEETS.deletions))
    .map(r => r[1])
    .filter((id, i, all) => !!id && all.indexOf(id) === i);

  purgeConsentIds(ids, 'reapply after restore');
  Logger.log(`Deletions are reapplied for ${ids.length} periods.`);
}

function dailyMaintenance() {
  const lock = LockService.getScriptLock();
  if (!lock.tryLock(CONFIG.LOCK_TIMEOUT_MS)) return;

  try {
    aggregateCompletedDays();
    deleteExpiredDays();
    pruneLeadingRows(getMainSheet(SHEETS.batchIds), 2, CONFIG.BATCH_ID_RETENTION_DAYS);
    pruneLeadingRows(getMainSheet(SHEETS.aggregates), 1, CONFIG.AGGREGATE_RETENTION_DAYS);
    deleteExpiredExports();
    warnAboutDeadlines();
  } finally {
    lock.releaseLock();
  }
}

function aggregateCompletedDays() {
  const registry = getMainSheet(SHEETS.registry);
  const today = dayKey(new Date());

  readRows(registry).forEach((r, i) => {
    if (r[0] >= today || r[3]) return;

    aggregateDay(r[0], SpreadsheetApp.openById(r[1]).getSheetByName(CONFIG.LOGS_SHEET));
    registry.getRange(i + 2, 4).setValue(iso(new Date()));
  });
}

function aggregateDay(day, logSheet) {
  const groups = {};

  readRows(logSheet).forEach(r => {
    const key = [r[LOG_COLUMN.build], r[LOG_COLUMN.category], getEntryKind(r)].join('\u0001');
    const group = groups[key] = groups[key] || { entries: 0, sessions: {} };

    group.entries++;
    group.sessions[r[LOG_COLUMN.sessionId]] = true;
  });

  const rows = [];
  const other = {};

  Object.keys(groups).forEach(key => {
    const parts = key.split('\u0001');
    const group = groups[key];
    const sessions = Object.keys(group.sessions);

    if (sessions.length >= CONFIG.AGGREGATE_MIN_SESSIONS) {
      rows.push([day, parts[0], parts[1], parts[2], group.entries, sessions.length]);
      return;
    }

    const otherKey = parts[0] + '\u0001' + parts[1];
    const merged = other[otherKey] = other[otherKey] || { entries: 0, sessions: {} };

    merged.entries += group.entries;
    sessions.forEach(s => { merged.sessions[s] = true; });
  });

  Object.keys(other).forEach(key => {
    const parts = key.split('\u0001');
    const sessions = Object.keys(other[key].sessions).length;

    if (sessions >= CONFIG.AGGREGATE_MIN_SESSIONS) {
      rows.push([day, parts[0], parts[1], 'other', other[key].entries, sessions]);
    }
  });

  if (rows.length > 0) appendRows(getMainSheet(SHEETS.aggregates), rows);
}

function getEntryKind(row) {
  const type = String(row[LOG_COLUMN.type]);

  if (type && type !== 'Log') {
    return 'error ' + (row[LOG_COLUMN.exception] || type) + ' ' + (row[LOG_COLUMN.code] || '');
  }

  const match = String(row[LOG_COLUMN.message]).match(/^(\[[^\]]+\]|[A-Za-z]+)(?::\s*([a-z]+(?: [a-z]+)?))?/);
  if (!match) return 'log';

  return match[2] ? match[1] + ' ' + match[2] : match[1];
}

function deleteExpiredDays() {
  const registry = getMainSheet(SHEETS.registry);
  const minDay = dayKey(new Date(Date.now() - (CONFIG.RAW_RETENTION_DAYS - 1) * DAY_MS));
  const rows = readRows(registry);

  for (let i = rows.length - 1; i >= 0; i--) {
    const r = rows[i];
    if (r[0] > minDay) continue;

    if (!r[3]) aggregateDay(r[0], SpreadsheetApp.openById(r[1]).getSheetByName(CONFIG.LOGS_SHEET));

    deleteFilePermanently(r[1]);
    registry.deleteRow(i + 2);
  }
}

function deleteExpiredExports() {
  const minTime = Date.now() - CONFIG.EXPORT_RETENTION_DAYS * DAY_MS;
  const files = DriveApp.getFolderById(getProp('EXPORT_FOLDER_ID')).getFiles();

  while (files.hasNext()) {
    const file = files.next();
    if (file.getDateCreated().getTime() < minTime) deleteFilePermanently(file.getId());
  }
}

function warnAboutDeadlines() {
  const warnTime = Date.now() + CONFIG.REQUEST_DEADLINE_WARNING_DAYS * DAY_MS;

  const pending = readRows(getMainSheet(SHEETS.requests))
    .filter(r => r[5] !== 'done' && parseTime(r[6]) && parseTime(r[6]).getTime() < warnTime)
    .map(r => `${r[1]} (${r[2]}, status ${r[5]}, deadline ${r[6]})`);

  if (pending.length > 0) notifyOwner('Feedback: data requests are close to the deadline', pending.join('\n'));
}

function purgeConsentIds(consentIds, reason) {
  if (!consentIds || consentIds.length === 0) return;

  const counts = {};
  consentIds.forEach(id => { counts[id] = 0; });

  const registry = getMainSheet(SHEETS.registry);

  readRows(registry).forEach((r, i) => {
    const logSheet = SpreadsheetApp.openById(r[1]).getSheetByName(CONFIG.LOGS_SHEET);
    const rows = readRows(logSheet);
    const kept = rows.filter(row => {
      const id = row[LOG_COLUMN.consentId];
      if (!(id in counts)) return true;

      counts[id]++;
      return false;
    });

    if (kept.length === rows.length) return;

    const newId = createDayLogSpreadsheet(r[0], kept);
    registry.getRange(i + 2, 2).setValue(newId);
    deleteFilePermanently(r[1]);
  });

  purgeExports(consentIds);

  const now = iso(new Date());
  appendRows(getMainSheet(SHEETS.deletions), consentIds.map(id => [now, id, reason, counts[id]]));
}

function purgeExports(consentIds) {
  const sheet = getMainSheet(SHEETS.requests);

  readRows(sheet).forEach((r, i) => {
    if (!r[7]) return;

    const ids = String(r[3]).split(' ');
    if (!consentIds.some(id => ids.indexOf(id) >= 0)) return;

    deleteFilePermanently(r[7]);
    sheet.getRange(i + 2, 8).setValue('');
  });
}

function getDayLogSheet(day) {
  const registry = getMainSheet(SHEETS.registry);
  const row = findRow(registry, 1, day);

  const id = row
    ? registry.getRange(row, 2).getValue()
    : createDayLogSpreadsheet(day, []);

  if (!row) appendRows(registry, [[day, id, iso(new Date()), '']]);

  return SpreadsheetApp.openById(id).getSheetByName(CONFIG.LOGS_SHEET);
}

function createDayLogSpreadsheet(day, rows) {
  const spreadsheet = SpreadsheetApp.create('Feedback logs ' + day);
  const sheet = spreadsheet.getSheets()[0];

  spreadsheet.setSpreadsheetTimeZone('Etc/UTC');
  sheet.setName(CONFIG.LOGS_SHEET);
  prepareSheet(sheet, LOG_HEADER);

  appendRows(sheet, rows.map(r => r.map(safe)));

  DriveApp.getFileById(spreadsheet.getId()).moveTo(DriveApp.getFolderById(getProp('DATA_FOLDER_ID')));

  return spreadsheet.getId();
}

function forEachDayLogSheet(action) {
  readRows(getMainSheet(SHEETS.registry)).forEach(r => {
    action(SpreadsheetApp.openById(r[1]).getSheetByName(CONFIG.LOGS_SHEET), r[0]);
  });
}

function isRevoked(consentId) {
  return hasValueInColumn(getMainSheet(SHEETS.revocations), 4, consentId);
}

function findConsent(consentId) {
  const sheet = getMainSheet(SHEETS.consents);
  const cells = findCells(sheet, 4, consentId);
  if (cells.length === 0) return null;

  const row = cells[cells.length - 1].getRow();
  return { verifier: String(sheet.getRange(row, 5).getValue()) };
}

function verify(secret, consentId) {
  if (!secret || !consentId) return false;

  const consent = findConsent(consentId);
  return !!consent && consent.verifier === sha256Hex(secret + ':' + consentId);
}

function sha256Hex(text) {
  return Utilities.computeDigest(Utilities.DigestAlgorithm.SHA_256, text, Utilities.Charset.UTF_8)
    .map(b => ((b + 256) % 256).toString(16).padStart(2, '0'))
    .join('');
}

function getMainSheet(definition) {
  const spreadsheet = SpreadsheetApp.openById(getProp('MAIN_SPREADSHEET_ID'));
  let sheet = spreadsheet.getSheetByName(definition.name);

  if (!sheet) {
    spreadsheet.setSpreadsheetTimeZone('Etc/UTC');
    sheet = spreadsheet.insertSheet(definition.name);
    prepareSheet(sheet, definition.header);
  }

  return sheet;
}

function prepareSheet(sheet, header) {
  sheet.getRange(1, 1, sheet.getMaxRows(), sheet.getMaxColumns()).setNumberFormat('@');
  sheet.getRange(1, 1, 1, header.length).setValues([header]);
  sheet.setFrozenRows(1);
}

function readRows(sheet) {
  const lastRow = sheet.getLastRow();
  if (lastRow < 2) return [];

  return sheet.getRange(2, 1, lastRow - 1, sheet.getLastColumn()).getValues()
    .map(r => r.map(v => v instanceof Date ? iso(v) : v));
}

function appendRows(sheet, rows) {
  if (rows.length === 0) return;

  const start = sheet.getLastRow() + 1;
  const missing = start + rows.length - 1 - sheet.getMaxRows();
  if (missing > 0) sheet.insertRowsAfter(sheet.getMaxRows(), missing);

  sheet.getRange(start, 1, rows.length, rows[0].length).setNumberFormat('@').setValues(rows.map(r => r.map(String)));
}

function pruneLeadingRows(sheet, timeColumn, retentionDays) {
  const rows = readRows(sheet);
  const minTime = Date.now() - retentionDays * DAY_MS;

  let count = 0;
  while (count < rows.length) {
    const time = parseTime(rows[count][timeColumn - 1]);
    if (time && time.getTime() >= minTime) break;
    count++;
  }

  if (count > 0) sheet.deleteRows(2, count);
}

function findCells(sheet, column, value) {
  const lastRow = sheet.getLastRow();
  if (lastRow < 2 || !value) return [];

  return sheet.getRange(2, column, lastRow - 1, 1)
    .createTextFinder(String(value))
    .matchEntireCell(true)
    .findAll();
}

function findRow(sheet, column, value) {
  const cells = findCells(sheet, column, value);
  return cells.length > 0 ? cells[0].getRow() : 0;
}

function hasValueInColumn(sheet, column, value) {
  return findCells(sheet, column, value).length > 0;
}

function deleteFilePermanently(fileId) {
  if (!fileId) return;

  try {
    Drive.Files.remove(fileId);
  } catch (err) {
    try {
      DriveApp.getFileById(fileId).setTrashed(true);
      console.warn('File is moved to the trash instead of a permanent deletion: ' + err.message);
    } catch (ignored) {
      console.warn('File is not found for deletion.');
    }
  }
}

function notifyOwner(subject, body) {
  const email = getProp('OWNER_EMAIL') || Session.getEffectiveUser().getEmail();
  if (email) MailApp.sendEmail(email, subject, body);
}

function respond(ok, error) {
  const answer = ok ? { ok: true } : { ok: false, error: error };
  return ContentService.createTextOutput(JSON.stringify(answer)).setMimeType(ContentService.MimeType.JSON);
}

function getProp(key) {
  return PropertiesService.getScriptProperties().getProperty(key);
}

function parseTime(value) {
  if (!value) return null;
  if (value instanceof Date) return value;

  const time = Date.parse(String(value));
  return isNaN(time) ? null : new Date(time);
}

function iso(date) {
  return Utilities.formatDate(date, 'Etc/UTC', "yyyy-MM-dd'T'HH:mm:ss.SSS'Z'");
}

function dayKey(date) {
  return Utilities.formatDate(date, 'Etc/UTC', 'yyyy-MM-dd');
}

function safe(value) {
  if (value === null || value === undefined) return '';

  const text = String(value);
  return /^[=+\-@]/.test(text) ? "'" + text : text;
}
