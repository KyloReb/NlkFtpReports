function doPost(e) {
  try {
    const SHEET_ID = '1arzsQd-YR1UA3ssMdZZ__8pXdhHjoRNh9s5z2nrdNcE';
    const SHEET_NAME = 'Kith';
    const START_ROW = 283;
    const ss = SpreadsheetApp.openById(SHEET_ID);
    const sheet = ss.getSheetByName(SHEET_NAME);
    if (!sheet) throw new Error('Sheet named ' + SHEET_NAME + ' not found');
    const payload = JSON.parse(e.postData.contents);
    const rows = Array.isArray(payload) ? payload : [payload];
    let next = START_ROW;
    const last = sheet.getLastRow();
    if (last >= START_ROW) next = last + 1;
    rows.forEach((row, i) => {
      sheet.getRange(next + i, 1, 1, row.length).setValues([row]);
    });
    return ContentService.createTextOutput(
      JSON.stringify({ ok: true, start: next, rows: rows.length })
    ).setMimeType(ContentService.MimeType.JSON);
  } catch (err) {
    return ContentService.createTextOutput(
      JSON.stringify({ ok: false, error: String(err) })
    ).setMimeType(ContentService.MimeType.JSON);
  }
}
