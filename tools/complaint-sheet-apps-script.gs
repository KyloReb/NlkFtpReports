const SHEET_ID = '1arzsQd-YR1UA3ssMdZZ__8pXdhHjoRNh9s5z2nrdNcE';
const TEMPLATE_NAME = 'POS COMPLAINT 2026';
const SHEET_NAME = 'Kith';
const START_ROW_2026 = 283;
const SETUP_TOKEN = 'nlk-setup-2027';

function findHeaderRow_(sheet) {
  const last = Math.max(1, sheet.getLastRow());
  const values = sheet.getRange(1, 2, last, 13).getValues();
  for (let i = 0; i < values.length; i++) {
    const trace = String(values[i][1] || '').toLowerCase();
    const amount = String(values[i][3] || '').toLowerCase();
    const advised = String(values[i][9] || '').toLowerCase();
    const hits = [trace, amount, advised].filter(v =>
      v.includes('trace') || v.includes('amount') || v.includes('advised')).length;
    if (hits >= 2) return i + 1;
  }
  return 0;
}

function findWorkbook_(year) {
  const name = 'POS COMPLAINT ' + year;
  const files = DriveApp.getFilesByName(name);
  if (files.hasNext()) return SpreadsheetApp.open(files.next());
  if (year === 2026) return SpreadsheetApp.openById(SHEET_ID);

  const template = DriveApp.getFilesByName(TEMPLATE_NAME);
  if (!template.hasNext()) throw new Error('Template workbook not found: ' + TEMPLATE_NAME);
  const ss = SpreadsheetApp.open(template.next().makeCopy(name));
  const sheet = ss.getSheetByName(SHEET_NAME);
  if (!sheet) throw new Error('Kith tab not found in ' + name);
  const headerRow = findHeaderRow_(sheet);
  const max = sheet.getMaxRows();
  if (max > headerRow) sheet.getRange(headerRow + 1, 1, max - headerRow, 14).clearContent();
  return ss;
}

function nextRow_(sheet, year) {
  const max = sheet.getMaxRows();
  let next = 0;
  if (max >= 1) {
    const values = sheet.getRange(1, 2, max, 9).getValues();
    for (let i = 0; i < values.length; i++) {
      if (values[i].some(v => v !== '' && v !== null)) next = i + 2;
    }
  }
  if (next === 0) {
    const header = findHeaderRow_(sheet);
    next = year === 2026 ? Math.max(START_ROW_2026, header + 1) : header + 1;
  }
  return next;
}

function setup() {
  const ss = findWorkbook_(2027);
  const sheet = ss.getSheetByName(SHEET_NAME);
  const headerRow = findHeaderRow_(sheet);
  if (!headerRow) throw new Error('Header row not found in ' + SHEET_NAME);
  const header = sheet.getRange(headerRow, 1, 1, 14).getValues()[0];
  const max = sheet.getMaxRows();
  if (max > headerRow) sheet.getRange(headerRow + 1, 1, max - headerRow, 14).clearContent();
  return {
    ok: true, v: 6, fileId: ss.getId(), url: ss.getUrl(),
    headerRow: headerRow, firstDataRow: headerRow + 1, header: header
  };
}

function text_(obj) {
  return ContentService.createTextOutput(JSON.stringify(obj))
    .setMimeType(ContentService.MimeType.JSON);
}

function doGet(e) {
  try {
    if (!e || !e.parameter || e.parameter.token !== SETUP_TOKEN)
      return text_({ ok: false, error: 'unauthorized', v: 6 });
    return text_(setup());
  } catch (err) {
    return text_({ ok: false, error: String(err), v: 6 });
  }
}

function writeToken_() {
  return String(PropertiesService.getScriptProperties().getProperty('WRITE_TOKEN') || '').trim();
}

function doPost(e) {
  try {
    const payload = JSON.parse(e.postData.contents);
    if (payload && payload.action === 'setup') {
      if (!e || !e.parameter || e.parameter.token !== SETUP_TOKEN)
        return text_({ ok: false, error: 'unauthorized', v: 6 });
      return text_(setup());
    }

    // Fail closed: writes require a shared token stored in Script Properties
    // (NLK_COMPLAINT_SHEET_TOKEN on the app side), never hardcoded in the repo.
    const expected = writeToken_();
    if (!expected) return text_({ ok: false, error: 'WRITE_TOKEN not configured', v: 6 });
    if (String(payload && payload.token || '') !== expected)
      return text_({ ok: false, error: 'unauthorized', v: 6 });

    const year = payload && payload.year ? Number(payload.year) : 2026;
    const rows = Array.isArray(payload)
      ? payload
      : (Array.isArray(payload.rows) ? payload.rows : [payload]);

    // An edit that changes the transaction year clears the old year's row.
    if (payload && payload.clearRow && payload.clearYear) {
      const oldSs = findWorkbook_(Number(payload.clearYear));
      const oldSheet = oldSs.getSheetByName(SHEET_NAME);
      if (oldSheet) oldSheet.getRange(Number(payload.clearRow), 1, 1, 14).clearContent();
    }

    const ss = findWorkbook_(year);
    const sheet = ss.getSheetByName(SHEET_NAME);
    if (!sheet) throw new Error('Sheet named ' + SHEET_NAME + ' not found');

    // A supplied row means "update this exact row" instead of appending.
    const next = payload && payload.row ? Number(payload.row) : nextRow_(sheet, year);
    rows.forEach((row, i) => {
      sheet.getRange(next + i, 1, 1, Math.min(row.length, 10)).setValues([row.slice(0, 10)]);
      // 11th cell maps to column N (Remarks); columns K-M stay untouched.
      if (row.length > 10 && row[10] !== '' && row[10] !== null && row[10] !== undefined) {
        sheet.getRange(next + i, 14, 1, 1).setValue(row[10]);
      }
    });
    return text_({ ok: true, year: year, start: next, rows: rows.length, v: 6 });
  } catch (err) {
    return text_({ ok: false, error: String(err), v: 6 });
  }
}
