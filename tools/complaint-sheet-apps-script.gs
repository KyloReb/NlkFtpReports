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

    // Column A is pre-numbered in the sheet, so getLastRow() cannot be used:
    // find the last row with actual data in columns B-J instead.
    let next = START_ROW;
    const maxRow = sheet.getMaxRows();
    if (maxRow >= START_ROW) {
      const values = sheet.getRange(START_ROW, 2, maxRow - START_ROW + 1, 9).getValues();
      for (let i = 0; i < values.length; i++) {
        if (values[i].some(v => v !== '' && v !== null)) next = START_ROW + i + 1;
      }
    }

    rows.forEach((row, i) => {
      sheet.getRange(next + i, 1, 1, row.length).setValues([row]);
    });
    return ContentService.createTextOutput(
      JSON.stringify({ ok: true, start: next, rows: rows.length, v: 2 })
    ).setMimeType(ContentService.MimeType.JSON);
  } catch (err) {
    return ContentService.createTextOutput(
      JSON.stringify({ ok: false, error: String(err), v: 2 })
    ).setMimeType(ContentService.MimeType.JSON);
  }
}
