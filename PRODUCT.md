# Product

<!-- impeccable:product-schema 1 -->

## Platform

web

## Users

**Primary user — confirmed with the operator:** an operations analyst whose daily job is reconciling POS/ATM report archives. In a typical session they locate a transaction in archived `.txt` reports, verify its card/account trace against the source line, and submit a complaint that is written to the shared Google Sheet.

No secondary audience has been confirmed. The app is LAN-only and has no authentication, so the working assumption is a small trusted operator group on the deployment network — **inferred**, not confirmed.

## Product Purpose

Turn raw, password-protected FTP/SFTP report archives into a fast, evidence-backed complaint workflow: browse and search archive entries, preview report text, resolve a BIN to its issuing bank, verify a submitted card or account against transaction lines, and export verified complaints to the year's workbook. Success means the analyst finds the correct source line quickly, the sheet receives exactly one row per complaint, and a failed send retries without duplicating rows.

## Positioning

A single LAN tool that combines archive reading, transaction verification, and complaint-sheet export. Unlike a generic text viewer, verification is grounded in the source line and its SHA-256 fingerprint; unlike a standalone spreadsheet workflow, row placement, idempotency and year routing are handled by the app. Archives and BIN data stay local; only verified fields cross the boundary to Google over HTTPS.

## Operating Context

Reports arrive via FTP/SFTP and are organized by month; the operator's Downloads folder is watched for new `.rar` files. `UnRAR.exe` lists and extracts entries. The app runs on a Windows deployment machine at `http://0.0.0.0:5080` and is opened in a browser on the LAN. Complaints land in the `Kith` tab of a year-named workbook through a Google Apps Script Web App; columns K–N are deliberately left for manual completion after banknet checks. The complaint-sheet URL is a bearer credential held only in a machine-level environment variable.

## Capabilities and Constraints

- Blazor Interactive Server, .NET 9. Main project `NlkFtpReports/NlkFtpReports.csproj`; test project `NlkFtpReports.Tests` (124 xUnit tests).
- LAN-only, no authentication, bound to `0.0.0.0:5080`.
- Archive listing via `UnRAR.exe l`, streamed text preview via `UnRAR.exe p`, cached per archive; tabs, split view, virtualized 160-line preview window and debounced search.
- Find with regex flags (case, whole word, regex), BIN lookup from a local CSV, ±2 context lines, source-line highlighting.
- Ticket submission by card (preferred) or account, with optional name, amount, date and trace, or by pasted complaint blocks. Verification searches reports near the transaction date, prioritizes configured auto-open patterns, and corrects wrong/masked identifiers from the most complete unmasked evidence row.
- `/tickets`: verify on open and immediately after submission; sort by any column including Amount, collapsible day groups, date filters by submitted or transaction date, inline detail with all parsed fields and evidence cards, compare strip with Amount copy, edit, reprocess, delete, CSV export, hide processed by default, shared Show not found toggle, navbar unprocessed ticket count.
- BSS compare overlay shows Date/Card/Account/Trace/Amount; on `NotFound` tickets the operator edits the lookup fields and enters the BSS amount to mark Payable, which saves those fields and the amount back to the ticket and completes its complaint-sheet row. Payable/Reversal screenshots are saved to `POSDWD` and uploaded to the app, appearing in the ticket's expanded detail once processed.
- Complaint-sheet export: one row per ticket at most once (`SheetSent`, `SheetRow`, `SheetYear`), failures stay unsent and retry; first write at row 283 in the 2026 workbook, clean-slate header+1 in later years; year follows `TransactionDate.Year`; app writes columns A–J (B = merchant name, I = `REVERSAL` or BSS classification or `pending`/`not found`), leaves K–N (Advised Bank, Tag BSS, Approved, Remarks) blank.
- Sending is disabled unless `NLK_COMPLAINT_SHEET_URL` is set; a `setx /M` change does not affect a running shell, so the variable must be injected into the app process. The URL must never be committed.
- SQLite at `<app>/Data/tickets.db` with WAL journaling and idempotent migrations. Stop the app before publishing; DLL/DB are locked while it runs.
- Terminology: "ticket" (one complaint), "evidence line", "matched row", "review reason", "transaction date" versus "submitted date", "daily number".
- Undecided / unconfirmed: whether more than one analyst uses the app concurrently; whether any WCAG conformance target is formally required.

## Brand Commitments

- Product name: **NLK FTP Reports**. Header badge: **RAR Reader**. Organization line: **Nationlink / INFOSERVE**.
- Existing identity assets: `NlkFtpReports/wwwroot/favicon.png` (used as the header logo) and `NlkFtpReports/wwwroot/nlkLogo.png`.
- Established voice: terse, operational, evidence-oriented; labels name the action or the field exactly (`Open in viewer`, `Copy evidence`, `Not found`, `Needs review`).
- Dual theme is an established product behavior (dark by default, light persisted to localStorage). This is a functional commitment, not a visual direction.
- No formal brand guidelines, palette document or typography license has been supplied — **absence noted, not filled in**.

## Evidence on Hand

- `README.md` — full design document, architecture, feature table, data flow, sheet column contract.
- `CODE_MAP.md` — route and component lookup index.
- `NlkFtpReports/appsettings.json` — watch directories, UnRAR path, BIN data path, ticket date window, auto-open patterns, quick links.
- `NlkFtpReports/wwwroot/css/app.css` — the incumbent token set and all component styles.
- `NlkFtpReports/Components/Layout/MainLayout.razor` — shell, brand copy, theme toggle.
- `tools/complaint-sheet-apps-script.gs` — the deployed Web App receiver contract.
- `C:\NlkFtpReports\Data\tickets.db` — live ticket data; `Data/bins.csv` — BIN lookup source.
- 85 passing xUnit tests; latest Impeccable audit snapshot under `.impeccable/audit/`.

## Product Principles

- **Evidence before assertion.** A verification is only as good as its source line; show the line, its archive/entry, line number and SHA-256, and print masked identifiers exactly as they appear.
- **Never lose a complaint.** A ticket is sent at most once; failed sends stay unsent and retry on the next load, and edits update the existing row instead of appending.
- **Local first, minimal egress.** Archives and BIN data remain on the LAN; only verified complaint fields go to Google over HTTPS, and columns reserved for human judgment stay blank.
- **Operator speed.** Cache listings and extracted text, keep search and find responsive, and verify immediately so the analyst never reloads to see the result.
- **Durable workflow over clever UI.** Keep the daily report mental model — archive, entry, line, ticket, sheet row — consistent across both pages.

## Accessibility & Inclusion

No formal conformance target has been declared. The app is used for high-stakes financial reconciliation, so keyboard access to every control, visible focus, non-color-only status labeling, and preserved loading feedback under `prefers-reduced-motion` are treated as required working assumptions — **inferred** from the incumbent implementation and its audits.
