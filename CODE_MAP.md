# CODE_MAP.md

Quick lookup index for this repository. Grep this file first when looking for a page, component, service, or flow. For architecture and rationale, see [`README.md`](README.md), which is the design document.

---

## 1. Routes and app shell

| Item | Location | Notes |
|---|---|---|
| Main page | `Components/Pages/Dashboard.razor` | `@page "/"` |
| Processed tickets | `Components/Pages/Tickets.razor` | `@page "/tickets"`; table, filters, evidence, "Open in viewer" deep link, BSS compare strip, BSS screenshot in processed detail |
| Compare for BSS | `Components/Pages/Compare.razor` | `@page "/tickets/compare?ticket=<id>"`; compact pop-out window with copy fields and Prev/Next |
| Email review | `Components/Pages/NewEmailReview.razor(.cs,.css)` | `@page "/new-email-review"`; default **Gmail inbox** tab (50 most recent messages across all senders, read-only header/body/image preview, Capture for review / Add to sender registry) plus review-first queue (AwaitingReview/Approved/Rejected/DeadLetter), editable ticket fields, Approve/Reject, sender registry editor |
| Attachment images | `Program.cs` | `GET /api/email-attachments/{messageId}/{id}` serves validated LAN-only review images (`no-store`) |
| Diagnostics | `Services/DiagnosticsEndpoint.cs` | `/diagnostics` and `/diagnostics/stats` (includes intake enabled, last poll, queue and dead-letter counts) |
| Render mode | `Components/App.razor` | `Routes @rendermode="RenderMode.InteractiveServer"` |
| Splash screen | `Components/App.razor` | `#fmc-preloader`, removed after 1.5 s |
| Global JS | `Components/App.razor` | `window.fmcFind`, `window.NlkTheme`, `window.nlkCopy`, `window.nlkShowBssOverlay`, `window.nlkDownload`, drag/resize handlers |
| Header/theme | `Components/Layout/MainLayout.razor` | Calls `NlkTheme.get/set/apply` |

The page is a three-pane layout in `Dashboard.razor`: package sidebar, archive contents tree, and viewer body. `Dashboard.razor` renders up to two `ViewerPanel` components (lines 269 and 282 area) for split view.

---

## 2. Component inventory

| Component | Files | Responsibility |
|---|---|---|
| `App` | `Components/App.razor` | HTML shell, splash, global JS helpers, keyboard shortcuts |
| `MainLayout` | `Components/Layout/MainLayout.razor` | Header (brand links to `/`), theme toggle, Tickets and Email review links with awaiting-count badges refreshed on navigation |
| `NewEmailReview` | `Components/Pages/NewEmailReview.razor(.cs,.css)` | Operator review of allowlisted emails; `Approve → Create Ticket` via `EmailApprovalService`, Reject with note, image gallery, sender registry editor |
| `Dashboard` | `Dashboard.razor`, `Dashboard.razor.cs` | Package/entry lists, tabs, split view, loading, zoom, drag-drop, toasts |
| `ViewerPanel` | `ViewerPanel.razor`, `ViewerPanel.razor.cs` | Find bar (with BIN badge), virtualized text preview, highlighting, scroll status, Quick Links + ticket menu items |
| `TicketSubmitDialog` | `Components/TicketSubmitDialog.razor(.cs)` | Hoisted in `Dashboard`; manual entry (card, account, optional **Name**, **Amount**, date, trace) **or pasted complaint text** (colon or whitespace-separated labels such as `CARD NO. 4748 …`), multiple editable rows, digit-only normalization feedback, validation; spinner and "Verifying…" feedback while `OnSubmitted` awaits immediate verification |
| `TicketBssStrip` | `Components/TicketBssStrip.razor` | Shared by `/tickets` detail and `/tickets/compare`; shows Date/Card/Account/Trace/Amount via `TicketEvidencePresenter.BssFields` with Copy buttons, Remarks, Mark processed and Show overlay |
| `Tickets` | `Components/Pages/Tickets.razor(.cs)` | Auto-processes Pending tickets on open; sorted by **transaction date** by default with collapsible day dividers (only in that sort order); From/To filters can target submitted or transaction date via a toggle; other sortable columns including a sortable **Amount** column, a sortable **Remarks** column (no Status column) and a narrow daily **Ticket #** column, bank mnemonic shown as a chip; each file card can show a stable ±20-line **Report preview** instead of redirecting; **Submit Ticket** button, filterable table with 1-based Ticket # and full card/account numbers, accordion rows, per-file evidence cards with an aligned table (parenthesized amounts marked **Reversal**) whose rows expand inline to the raw line; expanded detail row **inline beneath the selected ticket** (full merchant name chip after `Ticket #` followed by the shared `ClassificationBadge` (`REVERSAL` / `Payable` / `Successful`) and `Processed` chip, name, full bank, all parsed matched-row fields) with its evidence cards and a **View screenshot** button in the `BSS overlay supplied` strip for processed tickets that have an uploaded capture (opening the image in a dialog with **Open full size** and **Change screenshot** buttons), or an **Attach screenshot** button for processed tickets without one (dialog with a date/time sort toggle, side-by-side PNG preview, and an explicit Attach screenshot confirmation); CSV export; the pinned 240px Remarks column keeps a ~113px gap to `⋯` for the merchant pill at every viewport; on hover or focus-within of a row with a `MerchantName`, a pill with its first word (or first two when it starts with `RB`) fades in 8px after the badges without shifting any cell (full name in `title`, hidden from assistive tech, `⋯` stays clickable above it); reprocess/delete, per-row **Edit** (card, account, date, trace, account name, merchant name auto-filled from submission) with re-verification and in-place sheet-row update; missing card/account are auto-filled from the primary evidence row; verified tickets are exported to the complaint sheet at most once (`SheetSent`); email-sourced tickets show **Reply to sender** in detail, opening an editable template preview that sends a threaded manual reply via `EmailReplyService` |

### Dashboard key members (`Dashboard.razor.cs`)

- `OnInitializedAsync` — subscribes to `ArchiveWatcher.OnNewArchiveArrived`, scans packages.
- `FilterPackages`, `FilterEntries` — the sidebar and contents search bars (literal, case-insensitive). `FilterPackages` also applies the From/To date range via `GetSortDate`; `ClearDateFilter` resets it.
- `SelectPackage`, `LoadArchiveEntries` — entry listing via `ArchiveService.ListEntriesAsync` plus `BuildTree`/`FlattenTree`.
- `SelectEntry`, `AutoOpen` — open tabs; `LoadTabContentAsync` reads content and caches it.
- `RequestLoadRender`, `DelayedRenderAsync` — batch renders from background tab reads; active tab renders immediately.
- `SwitchTab`, `CloseTab`, `CloseAllTabs`, `SelectLeftTab`, `SelectRightTab`, `OnDrop` — tab management.
- `ApplyAutoZoom`, `ZoomIn/Out/Reset`, `ToggleWrap` — viewer display state. Non-split zoom defaults to 70%; manual +/- sets `_zoomManuallySet` so auto-zoom leaves it alone until split view is toggled.
- `OnFileDragStart` — calls `fmcFind.startDrag`.
- `OpenTicketDialog`, `CloseTicketDialog` — single dialog hoisted here because split view renders two `ViewerPanel`s. `OnTicketsSubmittedAsync` — awaits `TicketService.ProcessPendingAsync` when a submission completes and shows a toast, so tickets are verified from the Dashboard too.
- `TryOpenEvidenceLinkAsync`, `OnAfterRenderAsync` — handles `/?archive=…&entry=…&line=…` from the ticket review page and scrolls to the line.

### ViewerPanel key members (`ViewerPanel.razor.cs`)

- Parameters: `Tab`, `ZoomLevel`, `WrapText`, `IsRightPanel`, `RightMatchCount`, `OpenTabs`, `OnSelectLeftTab`, `OnSelectRightTab`, `OnZoomIn/Out/Reset`, `OnToggleWrap`.
- `OnFindInput`, `DelayedFindAsync` — 180 ms debounce; `OnFindInput` is synchronous and suppresses the binder's automatic render via `ShouldRender`.
- `RunFind`, `FlushFind`, `OnFindKeyDown` — run the search / apply a pending search before Enter/F3/Escape.
- `OnSearchModeChanged`, `ToggleSearchAll` — react to Aa/^w/.* and the "All ▦" scope toggle.
- `OnParametersSet`, `OnAfterRenderAsync` — reset the line window on tab change and re-measure line height on zoom/wrap changes.
- `HighlightLine` — builds highlight markup for the currently rendered lines.
- A floating circular `.ql-wrap` button at the viewer panel's bottom right is rendered in **every** viewer state (including no file open/opening/failed) and opens a `.ql-popover` containing **Submit Ticket** (calls `OnSubmitTicket` -> `Dashboard.OpenTicketDialog`), **Processed Tickets** (links to `/tickets`), then `NlkFtpSettings.QuickLinks` (toggle via `_linksOpen`; `.ql-backdrop` closes on outside click, Escape also closes).
- The viewer status bar renders a `.bin-wrap` > `.bin-badge` from `Find.BinInfo`/`Find.HasBinQuery` when the query contains 6+ digits: `BIN <digits> · [Mnemonic] Bank — Card · Type`. Hover/focus shows a `.bin-tooltip` card that opens upward with BIN + mnemonic chip on one row, bank chip on the next, then card name + type chip together. No PAN length or source-table pill is shown.
- `OnScroll`, `UpdateWindow` — throttled scroll; JS writes the status text, Blazor renders only when the visible window changes.
- `GoToSearchResult`, `FindNext`, `FindPrev` — navigation via `fmcFind.goToLine`.

Constants: `Overscan = 40`, `RenderCount = 160`, `TopPadding = 20`, `MaxResultsShown = 150`.

---

## 3. Service inventory

| Service | Lifetime | Key members |
|---|---|---|
| `SearchService` (`Services/SearchService.cs`) | Singleton | `CaseSensitive`, `WholeWord`, `RegexMode`, `OnChanged`, `ToggleCase/Word/Regex`, `GetJsFlags`, `BuildPattern(text, escape = true)` |
| `FindService` (`Services/FindService.cs`) | Scoped | `Text`, `Count`, `Index`, `SearchAllTabs`, `AllResults`, `MatchLines`, `MatchSet`, `Regex`, `LinesFor`, `BuildFindRegex`, `DoFind`, `RunOnContent`, `OnTabChanged`, `FindNext/Prev`, `Clear`, `ToggleSearchAll`, `OnSearchModeChanged` |
| `ArchiveService` (`Services/ArchiveService.cs`) | Scoped | `ScanDirectoryAsync`, `ListEntriesAsync`, `ReadTextEntryAsync`, `ReadMatchingTextEntriesAsync` (one bulk `unrar x` pass with wildcard masks), `GetPassword`, `GetStamp`, `CacheText`; scans watch/year folders plus `BackupDirectory` (dedup by filename, primary copy wins), `.rar` via `UnRAR.exe`, `.zip` via `ZipArchive` |
| `ArchiveWatcherService` (`Services/ArchiveWatcherService.cs`) | Singleton | `Start`, `OnNewArchiveArrived`, `CopyToBackup`; watches `DownloadsDirectory` for `NLK_Reports_*.rar/.zip`, copies all into `BackupDirectory`, `.rar` also into monthly folders |
| `BinService` (`Services/BinService.cs`) | Singleton | `Count`, `Lookup(text)`; loads `Data/bins.csv` once, resolves the first 6 digits to an issuing bank; `FindService` calls it from `UpdateBin` |
| `DiagnosticsEndpoint` (`Services/DiagnosticsEndpoint.cs`) | endpoint | `/diagnostics` HTML page, `/health` health check |
| `BssCompareState` (`Services/BssCompareState.cs`) | Singleton | `Current`, `Set(ticket, matchedRow)` — BSS lookup snapshot (Date `MM/dd/yyyy`, full unmasked Card, Account, Trace, Remarks, Processed, Amount) via `TicketEvidencePresenter.BssFields`; text protocol carries Amount on line 6 and `HasReversal` as meta index 9 (gate for Reversal screenshots); `ShowNotFound`, `SetShowNotFound`, `ShowNotFoundChanged` — shared preference (default off) toggled by overlay `POST /api/bss-compare/show-not-found` or `/tickets`; exposed at `GET /api/bss-compare` (JSON or `?format=text`, `?ticket=<id>`, `?step=-1|1`), polled by `tools/bss-compare-overlay.ps1` |
| `BssCompareQueue` (`Services/BssCompareQueue.cs`) | static | `Remaining(tickets, showNotFound)` (unprocessed, excluding Not found unless toggled on, in transaction-date desc, Id desc order), `Step` (Prev/Next within remaining; starts at first remaining when current is processed), `Position` — used by `GET /api/bss-compare` for stepping and `pos\|total` meta |
| `BssClassification` (`Services/BssClassification.cs`) | static | `Evaluate(requested, datrRow, bssAmount, bssTrace)` / `ParseAmount` — Payable (BSS > 0 with DATR 0 or no matched row), Successful (matching trace and amount) and Reversal (`REVERSAL`, no amount required); used by `TicketService.ClassifyBssAsync` via `POST /api/bss-compare/classify`; `TicketRecord.Remarks` is badged **Payable** (gold), **Successful** (green) or **REVERSAL** (red) in the table's Remarks column |
| `BssScreenshotStore` (`Services/BssScreenshotStore.cs`) | static | `PosdwdDir` (`C:\Users\Administrator\Desktop\POSDWD`), `PosdwdFile`, `IsSafeFileName`, `IsPng`, `SafePath`, `ResolvePath`, `SaveAsync`, `ListPosdwdFiles`, `AttachFromPosdwdAsync` — stores one PNG per ticket as `<TicketId>.png` in `<app>/Data/screenshots` (10 MB cap, PNG signature + filename containment checks); uploaded by `tools/bss-compare-overlay.ps1` via `POST /api/bss-compare/screenshot?ticketId=&name=`, attached from POSDWD by `/tickets`, previewed via `GET /api/bss-compare/posdwd-screenshot?name=` (`no-store`), and served via `GET /api/tickets/{id}/screenshot` (`no-store`) |
| `BssFieldEdit` | `Models/TicketModels.cs` | `BssFieldEdit(Date, Card, Account, Trace)` — optional overlay field payload on `BssClassificationRequest`; applied to `NotFound` tickets on successful classification |
| `BssProcessed` flag | `TicketRecord` / `TicketDb` | `BssProcessed`, `BssProcessedAtUtc`; `SetBssProcessedAsync` via `POST /api/bss-compare/processed`; overlay `Ctrl+Alt+P` (auto-advances on mark) and compare-strip button; table **Processed** badge, **Hide processed** filter, navbar unprocessed count badge; `BssScreenshot` stores the uploaded PNG filename shown in the expanded detail row once processed |
| `IdentifierNormalizer` (`Services/IdentifierNormalizer.cs`) | static | `DigitsOnly` (shared with `FindService.BuildFindRegex`), `Normalize` (masked detection), `Matches` (exact or trailing digits), `Mask` |
| `TicketDb` (`Services/TicketDb.cs`) | Singleton | SQLite store `<app>/Data/tickets.db`; `InsertAsync`, `UpdateAsync`, `ListAsync`, `GetAsync`, `DeleteAsync`, `ExistsDuplicateAsync`, `CountAsync`, `UnprocessedCountAsync(includeNotFound)`, `ProcessedCountAsync`, `StatusCountsAsync`; `NextDailyNumberAsync` uses `datetime(SubmittedAtUtc)` so offset timestamps are counted in the right local day, plus a one-time `TicketMeta` marker that renumbers old tickets; `MarkSheetSentAsync(id, row, year)`, `MarkSheetDirtyAsync`, `ListDirtyAsync`; `ReplaceEvidencesAsync` / `GetEvidencesAsync`; additive email intake tables (`EmailSubmissions`, `EmailAttachments`, `EmailPollRuns`, `EmailInboxDeadLetters`, `InboxLease`) and `IEmailSubmissionStore`; WAL, busy timeout, indexes, audit events |
| Email intake | `Services/EmailInboxPoller.cs`, `MailKitEmailClientFactory.cs`, `AttachmentStore.cs`, `SenderRegistry.cs`, `EmailContentNormalizer.cs`, `EmailComplaintParser.cs` | Hosted IMAPS poller (disabled unless `EmailInbox:Enabled=true` and credentials set); exact-address hot-reloadable `Data/senders.json`, `Message-Id` idempotency, `InboxLease`, image magic-byte/size caps, parsed pre-fill with `ParseWarning`; never calls `TicketService` |
| Email review / reply | `Services/EmailApprovalService.cs`, `EmailReplyTemplates.cs`, `EmailReplyService.cs`, `IEmailSmtpSender.cs` | Operator-only approval (`QueueAsync` → `ProcessPendingAsync`) and rejection; deterministic §9A templates + `AwaitingReports`, manual threaded SMTP reply with audit columns and `TicketEvents` |
| `TicketVerificationService` (`Services/TicketVerificationService.cs`) | Scoped | Date-scoped (configured ±N days) bulk extraction; **auto-opened reports first**; card-led then account fallback; exact-trace rows outrank mismatches and non-reversal rows outrank reversals; collects **all** matches; evidence + SHA-256 |
| `TicketService` (`Services/TicketService.cs`) | Scoped | `QueueAsync` (validate, dedupe, store as **Pending**), `ProcessPendingAsync` (process-wide lock; verify + persist all pending, then retry dirty sheet rows), `ReprocessAsync`, `UpdateEnteredFieldsAsync` (edit → reverify → in-place sheet update), `ListAsync`, `CountAsync`, `UnprocessedCountAsync`, `ProcessedCountAsync`, `SetBssProcessedAsync`, `SetBssScreenshotAsync`, `ListPosdwdScreenshots`, `AttachPosdwdScreenshotAsync`, `ClassifyBssAsync` (classification plus overlay field/amount write-back on `NotFound`, then `BssCompareState.Set` refresh), `DeleteAsync`; `VerifyAndApplyAsync` shared by processing, reprocess and edits |
| `TicketValidator` (`Services/TicketValidator.cs`) | static | `Validate(item)` — the single set of ticket rules, used by `TicketService` and `TicketSubmitDialog` |
| `TicketTextParser` (`Services/TicketTextParser.cs`) | static | `ParseAll(text)` — detects a tab-separated header row copied from Google Sheets / Excel (one ticket per data row, column aliases incl. `Card Number`, `Date of Transaction`, `Amount`, `Acct. Name`, `Merchant Name`; extra columns become reference text; `DBT Sale TID` is not a trace), otherwise splits free-form complaints on blank lines (merging internal blank lines); extracts card/account/date/trace/amount/name/merchant and fills `AccountName` from `Name:` / `Cardholder's name:` |
| `ArchiveDateParser` (`Services/ArchiveDateParser.cs`) | static | `TryParseFileNameDate` — the `MM-dd-yyyy` filename date, used by `ArchiveService`, `Dashboard` and `TicketVerificationService` |
| `BinResolver` (`Services/BinResolver.cs`) | static | `Resolve(value, BinService)` — shared digits-only/6-digit BIN lookup used by the viewer find bar and the ticket table's Bank column |
| `AutoOpenPatternMatcher` (`Services/AutoOpenPatternMatcher.cs`) | static | `Matches` / `IsDefault` — shared definition of the default auto-opened reports from `AutoOpenPatterns`; used by `Dashboard.AutoOpenKeyReports` and ticket verification |
| `TicketEvidencePresenter` (`Services/TicketEvidencePresenter.cs`) | static | `Order` (default DATR first, then other defaults, then by file/line), `Group` (one card per report file), `PrimaryEvidence`/`PrimaryLine` (prefers a non-reversal row with a non-zero amount across all files, falling back to the most complete same-transaction row when every amount is 0.00), `BssFields`, `EffectiveAmount` and `SnippetWindow` (clamped ±N line preview window) |
| `AmountParser` (`Services/AmountParser.cs`) | static | `TryParse(value, out decimal)` strips currency marks, commas and parentheses and returns a positive amount |
| `TransactionRowParser` (`Services/TransactionRowParser.cs`) | static | `TryParse(line)` and `IsHeader(line)` — DATR-style transaction rows; card/account fields preserve mask characters (`474844******0543`) so evidence displays them verbatim |
| `ComplaintSheetService` (`Services/ComplaintSheetService.cs`) | Singleton | `SendAsync(rows, year, targetRow?, clearYear?, clearRow?)` → `SheetSendResult(Ok, StartRow)`; POSTs A–J rows to the Web App URL from `NLK_COMPLAINT_SHEET_URL`, adding a shared `token` from `NLK_COMPLAINT_SHEET_TOKEN` when set and optionally updating an exact row or clearing a row in another year; blank URL skips with no HTTP; one retry, never throws. `MarkSheetSentAsync` lives on `TicketDb` |
| `TicketFilters` (`Services/TicketFilters.cs`) | static | `Apply(..., hideProcessed, showNotFound)` — single definition of the tickets-page filters; hides Not found unless `showNotFound` is on; date range uses either `SubmittedAtUtc.ToLocalTime()` or `TransactionDate` depending on the selected basis |
| `ComplaintSheetRow` (`Services/ComplaintSheetRow.cs`) | static | `FromTicket(ticket, evidences, bins, accountName)` builds the 10-cell row (B = `ticket.MerchantName`, H = `accountName`, I = `REVERSAL` else `ticket.Remarks` else `pending`/`not found`); `ExtractAccountName(referenceText)`; `ReconcileIdentifiers(ticket)` fills blanks and replaces wrong card/account values using the longest unmasked evidence value (masked rows and placeholders like `0` are skipped) |

`FindService` is shared by both `ViewerPanel` instances in a circuit, so the find text and results are common to left and right panels. `SearchService` is a singleton shared by the two viewer find bars only; the sidebar filters are independent literal searches. `BinService` is a singleton shared app-wide and exposes `BinInfo`/`HasBinQuery` through `FindService`.

BIN data: `Data/bins.csv` (normalized, 3038 prefixes) is loaded by `BinService`; `Data/BANCNET BIN RANGES.csv` is the raw Google Sheets export and `tools/build-bins.ps1` regenerates the normalized file from it. Paths come from `NlkFtpSettings:BinDataPath` (default `<app>/Data/bins.csv`).

`LinesFor` caches `string.Split('\n')` in a `ConditionalWeakTable<string, string[]>` keyed by the immutable content string. `BuildFindRegex` strips `-`, `_` and whitespace from numeric input and inserts optional `[\s_-]?` between digits.

---

## 4. Models and records

| Type | Location |
|---|---|
| `OpenTab` | `Models/OpenTab.cs` |
| `BinInfo` (`Bin`, `Bank`, `Mnemonic`, `CardName`, `CardType`, `Section`) | `Models/BinInfo.cs` |
| `RarPackageInfo`, `RarEntryInfo`, `IArchiveService` | `Services/IArchiveService.cs` |
| `TreeNode`, `ToastMessage` | `Components/Pages/Dashboard.razor.cs` |
| `TicketRecord`, `TicketSubmitItem`, `TicketVerificationResult`, `TicketStatus`, `MatchBasis`, `Confidence`, `TicketEvidence` | `Models/TicketModels.cs` |
| `NormalizedIdentifier` | `Services/IdentifierNormalizer.cs` |
| `SearchResult` (`TabIndex`, `FileName`, `LineNumber`, `LineText`, `BeforeText`, `MatchText`, `AfterText`), `FindResult` | `Services/FindService.cs` |

---

## 5. Key flows

### Package list and entry tree
`Dashboard.OnInitializedAsync` → `RefreshPackages` → `ArchiveService.ScanDirectoryAsync` (configured directory plus sibling `NLK Reports *` folders). The package list can be narrowed by the text box and an inclusive From/To date range, matched against `GetSortDate` (the `MM-dd-yyyy` date in the filename, falling back to `LastModified`). Selecting a package → `LoadArchiveEntries` → `ListEntriesAsync` (`unrar l`) → `BuildTree`/`FlattenTree`.

### Tab content load
`SelectEntry` or auto-open → `LoadTabContentAsync` → `ArchiveService.ReadTextEntryAsync` (`unrar p`) → text cache → `RequestLoadRender`. Reopening a cached tab avoids starting another process.

### Find / search
Find bar `oninput` → `OnFindInput` (suppress render, restart 180 ms timer) → `DelayedFindAsync` → `RunFind` → `FindService.DoFind` → `BuildFindRegex` → `SearchService.BuildPattern` → match lines via `LinesFor`. All loaded tabs are scanned when `SearchAllTabs` is on. `SearchResult.BeforeText`/`MatchText`/`AfterText` hold a snippet centred on the match so the searched text is visible in the row (with `<mark class="sar-match">`). Results are rendered as at most 150 rows; a "Showing N of M" hint is displayed for larger sets. `RunFindAndJumpAsync` reveals the first hit after the debounced search: it scrolls to the first match in the active tab, or calls `GoToSearchResult` on the first all-tabs result.

`DoFind` also calls `UpdateBin`: when the query has 6+ digits (and regex mode is off), `BinService.Lookup` resolves the first 6 digits to a bank and the status bar shows a `.bin-badge` with bank, mnemonic and card name/type; an unmatched BIN shows "BIN not found".

### Virtualization and scroll
`ViewerPanel.razor` renders lines `_visibleStart` … `_visibleStart + RenderCount - 1` inside `.viewer-spacer`, whose height is `totalLines * lineHeight + 40`. `fmcFind.getViewState` reports `scrollTop`, `clientHeight`, `scrollHeight` and the averaged line height; `OnScroll` calls `fmcFind.setScrollStatus` (no render) and `UpdateWindow` (render only when the window changes). Zoom and wrap set `_pendingMeasure` so the line height is re-measured.

### Navigation
`FindNext`/`FindPrev`/`GoToSearchResult` call `fmcFind.goToLine(line, panelIndex)`, which scrolls to a computed pixel offset because the target line is usually not in the DOM. The scroll event then updates the window.

### Watcher and diagnostics
`ArchiveWatcherService.OnNewArchiveArrived` → `Dashboard.OnNewArchiveDetected` → toast + `RefreshPackages`. Diagnostics live at `/diagnostics` and `/health`.

### Ticket verification
Viewer Quick Links → **Submit Ticket** → `Dashboard.OpenTicketDialog` → `TicketSubmitDialog.SubmitAsync` → `TicketService.SubmitAsync` (validate → dedupe → `TicketVerificationService.VerifyAsync` → `TicketDb.InsertAsync`). Identifier fields are reduced to digits by `IdentifierNormalizer` (same rule as the find bar); masked cards match trailing digits. Verification scans archives within `NlkFtpSettings.TicketDateWindowDays` (±3), closest date first, extracts reports in one `unrar x` pass per archive, checks `AutoOpenPatterns` matches first and the remaining reports afterwards, parses transaction rows, and prefers card over account. **All** matching lines are stored as evidence (verbatim line, header, ±2 context, line number, source, SHA-256); `/tickets` shows up to 50, grouped into one card per file, with auto-opened DATR reports first and lines in line-number order. Deleting a ticket also deletes its evidence rows and stored fingerprints. Each evidence row deep-links to `/?archive=…&entry=…&line=…`; `Dashboard` selects the exact entry (file-name fallback) and highlights the line.

### Complaint sheet export
`TicketService.QueueAsync` extracts the cardholder name from the dialog-only `ReferenceText` into the persisted `AccountName` and stores the dialog's `MerchantName`. After `_db.UpdateAsync` in `ProcessPendingAsync` and `ReprocessAsync`, `ComplaintSheetRow.FromTicket` maps eligible tickets (Verified / NeedsReview / NotFound, not already `SheetSent`) to an A–J row and `ComplaintSheetService.SendAsync` POSTs one row per ticket to the Apps Script Web App. Only a successful response calls `TicketDb.MarkSheetSentAsync`; failures are logged and remain unsent for the next `/tickets` load, and never affect verification. The payload carries the ticket's transaction year; the Apps Script (`tools/complaint-sheet-apps-script.gs`, deployment `NlkFtp`) finds the **POS COMPLAINT &lt;year&gt;** workbook by name, creating it from the prior year's template on first use, and writes to its **Kith** tab. The 2026 workbook starts at row 283 and appends below the last row with data in columns B–J (column A is pre-numbered and deliberately ignored); a freshly created year is a clean slate whose first data row is directly below the table header. Column B receives `TicketRecord.MerchantName` from a pasted table (blank when none was supplied) and column I (Findings) receives `REVERSAL` (authoritative) or the BSS classification (`Payable` / `Successful`) or `pending`/`not found`; on a `NotFound` ticket classified Payable in the overlay, `TicketService.ClassifyBssAsync` saves the trimmed edited Date/Card/Account/Trace (falling back to `BssTrace` when the lookup Trace is blank) and BSS amount to the ticket and marks `SheetDirty`, so column E and the identifiers are filled on the next `/tickets` load; columns K–N (Advised Bank, Tag BSS, Approved, Remarks) are left blank — the 10-cell A–J payload needs no Apps Script redeploy. The `/exec` URL is a machine-level env var and is never stored in the repo.

---

## 6. JavaScript interop map

All helpers are defined in `Components/App.razor`.

| Function | Purpose | C# call site |
|---|---|---|
| `fmcFind.goToLine(line, panelIndex)` | Scroll to computed line offset | `ViewerPanel.GoToSearchResult`, `FindNext`, `FindPrev` |
| `fmcFind.goToEvidenceLine(line, panelIndex)` | Scroll to evidence line and highlight `span.ln[data-line]` (retries while virtualization renders) | `Dashboard.OnAfterRenderAsync` evidence deep link |
| `fmcFind.getViewState(panelIndex)` | `[scrollTop, clientHeight, scrollHeight, avgLineHeight]` | `ViewerPanel.OnScroll`, `OnAfterRenderAsync` |
| `fmcFind.setScrollStatus(panelIndex, line, pct, total)` | Write Line/% text into `.viewer-status [data-role]` | `ViewerPanel.OnScroll` |
| `fmcFind.getScrollPos(panelIndex)` | Legacy position helper; no current C# caller | — |
| `fmcFind.startDrag(filePath, fileName)` | Set drag data for tree nodes | `Dashboard.OnFileDragStart` |
| `fmcFind._panel`, `fmcFind._lineHeight` | Internal helpers for the above | — |
| `NlkTheme.get/set/apply` | Persist dark/light theme | `MainLayout` |
| `nlkCopy(text)` | Copy evidence to clipboard (secure-context API with `execCommand` fallback) | `Tickets.CopyEvidenceAsync` |
| `nlkDownload(fileName, text)` | Download CSV via Blob | `Tickets.ExportCsvAsync` |

Note: the Ctrl+F / Escape handler in `App.razor` references `#find-input` and `fmcFind.clear()`, neither of which exists in the current markup/JS. Escape is handled by `ViewerPanel.OnFindKeyDown` instead.

---

## 7. Landmark CSS classes (`wwwroot/css/app.css`)

- Layout: `.split-pane`, `.pane-sidebar`, `.pane-contents`, `.viewer-body`, `.viewer-panel`.
- Lists/tree: `.package-list`, `.folder-header`, `.package-item`, `.sidebar-toolbar`, `.search-box`, `.date-filter`, `.date-error`.
- Find bar: `.find-bar`, `.find-mode`, `.find-count`, `.search-all-results`, `.sar-item`, `.sar-more`.
- Viewer: `.viewer-content`, `.viewer-spacer`, `pre.virtual-lines`, `.pre-line-numbers span.ln`, `.viewer-status [data-role="line|pct"]`.
- Highlighting: `mark.fmc-line`, `mark.fmc-active`, `mark.fmc-match`, `span.ln.evidence-hit`.
- Quick links: `.ql-wrap`, `.ql-button`, `.ql-popover`, `.ql-backdrop`, `.ql-item`, `.ql-action`.
- Ticket dialog: `.tk-backdrop`, `.tk-dialog`, `.tk-grid`, `.tk-field`, `.tk-norm`, `.tk-results`, `.tk-btn`.
- Responsive breakpoints at 900/700px: page actions wrap and stack, filters go full-width, the table keeps a minimum width with a `.tk-scroll-hint`, and the header hides its subtitle/badge; focus rings and larger `.tk-mini` targets improve accessibility.
- Tickets page: `.tk-page`, `.tk-filters`, `.tk-table`, `.tk-badge`, `.tk-evidence`, `.tk-proof`, `.tk-matched`, `.tk-hash`; detail strip `.tk-detail-sections`, `.tk-detail-section`, compact `.tk-detail-overview`, `.tk-detail-tiles`, `.tk-detail-tile`, `.tk-detail-label`, `.tk-detail-value`, `.tk-key`, `.tk-bss-shot-btn`, `.tk-screenshot-dialog-img`, `.tk-attach-list`, `.tk-attach-item`, `.tk-attach-body`, `.tk-attach-preview-img`, `.tk-review-cell`, `.tk-review-inner`, `.tk-review-badges`, `.tk-merchant-hint`, `.tk-detail-merchant`; review severity `.tk-review-note.tk-warn/.tk-ok/.tk-error`.
- Merchant hover isolation: the table pins columns 1, 2, 10 (`240px` Remarks) and 11 (`46px` actions) while `calc((100% - 370px) * …)` widths on columns 3–9 let only data columns absorb wide-screen slack, so the badges→`⋯` gap stays ~113px at every viewport; `.tk-review-badges` anchors `.tk-merchant-hint` at `left: calc(100% + 8px)` (`opacity`/`transform` only, max-width 120px, full name in `title`, `aria-hidden="true"`, `pointer-events: auto` on hover so the tooltip works); no cell shifts or width/padding/display changes on hover, and `.tk-row-menu` keeps `z-index: 1` so `⋯` stays clickable if a 120px pill reaches it; reduced motion drops transitions.

---

## 8. Deployment and operations

- Live deployment folder: `C:\NlkFtpReports`; URL `http://172.31.0.152:5080` (also `http://localhost:5080`).
- Normal startup: scheduled task `NlkFtpReports`, triggers At Startup + At Logon, S4U principal (no stored password), `IgnoreNew`, restart on failure, no time limit; action `dotnet NlkFtpReports.dll --urls http://0.0.0.0:5080` from `C:\NlkFtpReports`.
- `Start-Network.bat` in that folder kills the listener on port 5080 and starts the same command. It does **not** build — publish first, with the app stopped. It is now a manual fallback only.
- Password: `NLK_ARCHIVE_PASSWORD`, default `nlk01`. WinRAR path: `C:\Program Files\WinRAR\UnRAR.exe`.
- Complaint sheet: `NLK_COMPLAINT_SHEET_URL` (machine-level env var, Web App `/exec` URL — never committed) and `NLK_COMPLAINT_SHEET_TOKEN` (shared write token matching the Apps Script `WRITE_TOKEN` property). Unset URL disables sending. Set it as a **system** variable so the S4U scheduled task inherits it, then restart the app. Deploy from **Tools → Script editor** (older Sheets UI) → New deployment → Web app, Execute as: Me, Anyone.
- Publish: `dotnet publish NlkFtpReports/NlkFtpReports.csproj -c Release -o C:\NlkFtpReports`.
- `App.razor` appends `?v=<app.css timestamp>` to the stylesheet URL so browser caching cannot serve stale CSS after a deploy. Critical virtual-window positioning is also inline in `ViewerPanel.razor` as a fallback.
- Firewall: enabled inbound Allow rule "NlkFtpReports 5080", all profiles, program Any, edge traversal blocked (LAN only, no login).
- Open items: DHCP address `172.31.0.152` may change (reserve MAC `64-82-14-33-D0-FD`); PC name also resolves to VirtualBox adapter `192.168.56.1`, so it is not a reliable URL; the site is unavailable when this laptop is off/asleep.

---

## 9. Maintenance

Update this file when a component, service, JS helper, or major flow changes. Keep `README.md` as the single design document.

To refresh BIN data: replace `Data/BANCNET BIN RANGES.csv` with a fresh Google Sheets CSV export, then run `powershell -ExecutionPolicy Bypass -File tools/build-bins.ps1`. This writes `Data/bins.csv` (app lookup) and `Data/bins.xlsx` (Excel view with the Bin column formatted as Text so leading zeros survive). Copy `Data/bins.csv` to the deployment folder when publishing (the csproj copies it automatically); `bins.xlsx` is not needed at runtime.
