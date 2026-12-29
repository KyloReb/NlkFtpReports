# NlkFtpReports

A Blazor Interactive Server application for browsing, searching, and previewing `.txt` files inside password-protected `.rar` archives. Designed for daily report workflows where archives arrive via FTP/SFTP and are organized by month.

This README is the **design document**. For a file/flow lookup index, see [`CODE_MAP.md`](CODE_MAP.md).

---

## Architecture

```mermaid
flowchart TD
    Browser["Browser (Interactive Server)"]
    App["App.razor — Root layout + splash + global JS"]
    MainLayout["MainLayout.razor — Header + theme toggle"]
    Dashboard["Dashboard.razor — 3-panel layout"]
    ViewerPanel["ViewerPanel.razor — Reusable preview panel"]

    subgraph Services ["Services (DI)"]
        ArchiveService["ArchiveService<br/>UnRAR.exe wrapper + text/listing caches"]
        ArchiveWatcher["ArchiveWatcherService<br/>FileSystemWatcher"]
        SearchService["SearchService<br/>Search flags (Aa/^w/.*)"]
        FindService["FindService<br/>Find state + compiled regex + line cache"]
        BinService["BinService<br/>BIN -> issuing bank (local CSV)"]
    end

    subgraph Models ["Data models"]
        RarPackageInfo
        RarEntryInfo
        OpenTab
        TreeNode
    end

    Browser <--> App
    App --> MainLayout
    MainLayout --> Dashboard
    Dashboard --> ViewerPanel
    Dashboard --> Services
    ViewerPanel --> FindService
    FindService --> SearchService
    FindService --> BinService
    ArchiveWatcher -->|new file event| Dashboard
```

---

## Panel layout

```mermaid
flowchart LR
    subgraph AppShell ["App shell"]
        Header["Header — brand, theme toggle"]
        SplitPane["Split pane (3-panel flexbox)"]
    end

    subgraph Sidebar ["Left: pane-sidebar"]
        PkgToolbar["Toolbar — filter + Aa/^w/.* + refresh"]
        PkgList["Package list — grouped by month folder"]
        StatusBar["Status bar"]
    end

    subgraph Contents ["Middle: pane-contents"]
        FileToolbar["Toolbar — filter + Aa/^w/.*"]
        FileTree["Entry tree — NLK_REPORTS_EMV sorted top"]
        ResizeHandle["Drag handle"]
    end

    subgraph Viewer ["Right: pane-viewer"]
        TabBar["Tab bar — file tabs + split/close"]
        ViewerBody["viewer-body — flex row"]
        ViewerBody --> Panel1["ViewerPanel (left)"]
        ViewerBody --> Panel2["ViewerPanel (right, split)"]
    end

    AppShell --> Sidebar
    AppShell --> Contents
    AppShell --> Viewer
```

---

## Key features

| Feature | Detail |
|---|---|
| **Archive listing** | `UnRAR.exe l` — lists 900+ entries in ~0.14s, cached per archive |
| **Text preview** | `UnRAR.exe p` — streams a single entry, cached so reopens are instant |
| **File watcher** | Detects new `.rar` files in Downloads, copies to monthly folder |
| **Tabs** | Open multiple files side by side |
| **Split view** | Compare two files simultaneously |
| **Find in file** | Server-side regex with row highlighting; numeric input with dashes, spaces or underscores is read as one number |
| **Fast search** | 180 ms debounce, cached line splits, virtualized 160-line window, capped all-tabs results |
| **Auto-Zoom** | Adjusts font size when panels are collapsed (50% / 70% / 100%) |
| **Theme toggle** | Dark/light mode persisted to localStorage |
| **NLK_REPORTS_EMV pin** | Priority folder sorted to top of file tree |
| **BIN lookup** | A find query with 6+ digits shows the issuing bank, mnemonic and card type in a badge; data is a local CSV generated from the BancNet sheet |
| **Ticket submission** | Quick Links → Submit Ticket. Enter card (preferred) or account, an optional **Name** (used for the sheet's Account Name column), **Merchant name** (used for the sheet's column B) and **Amount** (overrides the sheet's Amount column), date picker and optional trace, or switch to **Paste text** and paste complaint blocks (blank line between complaints) or copy rows with headers from Google Sheets / Excel (one ticket per row; `Card Number`, `Date of Transaction`, `Amount`, `Acct. Name`, `Merchant Name` are mapped, other columns stay as reference text). Submitting shows progress while the tickets are verified immediately — no reload needed, from either the Dashboard or Processed Tickets. Wrong or masked card/account values are corrected from the matched evidence row |
| **Transaction verification** | Card-led lookup across archives near the entered date (±3 days by default, closest first). Reports matching `AutoOpenPatterns` are checked **first**, with the remaining reports as fallback. Account is used only when no card was supplied; a card that fails never silently falls back, but an account candidate is shown for review |
| **Processed tickets** | `/tickets` — verifies pending tickets on open and right after submission; table sorted by **transaction date** by default with collapsible day separators (Today / Yesterday + date + count), and sortable by any other column; From/To date filters can apply to either **submitted** or **transaction** date via a toggle; a daily-resetting Ticket # (first ticket of each local day is #1), full card/account numbers, `MM/dd/yyyy` dates, a sortable **Amount** column (submitted or BSS-classified amount) and a bank mnemonic chip, plus stored evidence: **all** matched lines (up to 50 shown), grouped one card per report file titled with the file name, auto-opened DATR reports first and lines in order. Each card shows an aligned parsed transaction table (verbatim text available on demand), ±2 context, source archive/entry, SHA-256 fingerprint and verification time; click a ticket row to expand a larger detail row **directly beneath that ticket** with the cardholder name, full bank name and every parsed field of the matched row (date/time, sequence, trace, ATM trace, code, account, card, amount, fee), plus its evidence cards; the matched row is chosen from all evidence files, preferring a non-reversal row with a non-zero amount and falling back to the stored primary only when every row is `0.00`, so the BSS overlay and complaint sheet see the real amount; and "Show preview" opens a stable ±20-line report snippet inside the card (highlighting the matched lines) — "Open in viewer" remains available as a secondary link to the full report. **Submit Ticket** reuses the viewer dialog; CSV export and reprocess included. Each row has an **Edit** action for the entered fields (card, account, date, trace, account name, merchant name — auto-filled from submission when supplied): saving re-verifies the ticket and updates its existing complaint-sheet row in place. the Remarks (240px) and `⋯` columns are pinned so the ~113px gap between them stays constant on wide screens; hovering a row with a merchant name fades its first word (or first two when it starts with `RB`) into that space 8px after the badges without shifting any cell, changing any column width, or moving any other row (`⋯` stays clickable above a 120px pill), and the expanded detail shows the full merchant name after `Ticket #`. Missing, wrong or masked card/account values are filled or corrected from the most complete unmasked evidence row. The filter bar defaults to **Hide processed** and **Show not found** off; the navbar Tickets link shows the unprocessed actionable count (hidden at 0, excluding Not found unless **Show not found** is on, with total/processed detail in the tooltip). Deleting a ticket removes its evidence and fingerprints |
| **Complaint sheet export** | Verified tickets (Verified / Needs review / Not found) are written automatically to the **Kith** tab of the complaint workbook after verification on `/tickets` and after reprocessing; the first row is 283, then rows append below the last used row. Sending is disabled unless `NLK_COMPLAINT_SHEET_URL` is set. A ticket is sent at most once (`SheetSent` flag); failures stay unsent and retry on the next `/tickets` load. Full card/account numbers are sent over HTTPS. |

### Ticket storage and verification notes

Tickets are stored in SQLite at `<app>/Data/tickets.db` (`NlkFtpSettings:TicketDbPath`), created on startup with WAL journaling. Trigger codes are `Verified`, `NeedsReview`, `NotFound` and `Failed`, each with a match basis (Card/Account), confidence and review reason. To keep verification fast, reports are extracted once per archive with a single wildcard `unrar x` pass rather than one process per file, the archive closest to the ticket date is scanned first, and archive/report filenames are filtered by date before parsing rows. Rows whose amount/fee is parenthesized (a reversal) keep those values as printed and are badged **Reversal** in the evidence table; tickets with any reversal also show `· Reversal` in the Remarks column. Exact-trace rows outrank rows with a different trace, so a later line with the correct trace becomes the verified evidence. Daily ticket numbers are assigned per **local** day and stored on each ticket; timestamps with a `+08:00` offset are normalized before counting, so a ticket near midnight is never counted into the next day. A one-time startup migration renumbers existing tickets by local day if they were created by an older build. Evidence rows that print a masked card (for example `474844******0543`) are displayed exactly as printed instead of being cut to the leading digits. When reconciling a ticket's card/account, masked rows are ignored and the most complete unmasked value from the evidence is used, so a short prefix never overwrites the full number. The table's Bank column uses the same BIN lookup as the viewer find bar.

### Complaint sheet export

Processed tickets are written automatically to the **Kith** tab of the workbook named for the ticket's transaction year (**POS COMPLAINT 2026**, **POS COMPLAINT 2027**, …) after verification on `/tickets` and after reprocessing. The Apps Script finds that workbook by name in Drive and creates it as a full copy of the previous year's workbook on first use; a newly created year is a clean slate whose first data row is directly below the table header, while the 2026 workbook keeps its row-283 / columns-B–J rule. The first write is at **row 283**; subsequent rows append below the last row containing data in columns B–J. Column A is pre-numbered in the sheet and is deliberately ignored when finding the next row, so its existing numbers do not push the export down. Only Verified, Needs review and Not found tickets are sent — Pending and Failed never are — and each ticket is sent at most once: `SheetSent`, `SheetRow` and `SheetYear` are set only after a successful POST, so a failed send stays unsent and retries on the next `/tickets` load. Editing a sent ticket updates that exact row instead of appending; if the edit changes the transaction year, the old year's row is cleared first. Nothing is written at all while `NLK_COMPLAINT_SHEET_URL` is unset.

Columns A–J are: A blank (the sheet has its own numbering), B merchant name from a pasted table (blank when none was supplied), C trace number, D transaction date as `dd-MMM-yy` (e.g. `19-Dec-26`, not the app's `MM/dd/yyyy`), E the primary evidence row's TRAN AMOUNT as a positive number with parentheses stripped (`(635.00)` → `635.00`), F full card number, G full account number, H cardholder name captured from a pasted complaint's `Name:` / `Cardholder's name:` line or `Acct. Name` column (blank when the client did not send one), I Findings, and J the bank mnemonic from the shared `BinResolver` (blank when no BIN matches). Findings is `REVERSAL` if any evidence line is a reversal (overrides everything), otherwise the BSS classification (`Payable` / `Successful`) once classified, otherwise `pending` for Verified / Needs review, `for next-day report` when `ReviewReason` is `AwaitingReports` (same-day transaction date), and `not found` for other Not found tickets. `pending` is intentional: the sheet is corrected later after checking banknet. Columns **K–N** are **Advised Bank**, **Tag BSS**, **Approved** and **Remarks**; they are part of the copied sheet layout but are deliberately left blank.

**Deployment (done by the operator, not committed):** the receiver is a Google Apps Script Web App named `NlkFtp`, with source in `tools/complaint-sheet-apps-script.gs`. In the older Sheets UI open **Tools → Script editor** (not Extensions → Apps Script), paste the script, then **Deploy → New deployment → Web app** with *Execute as: Me* and *Who has access: Anyone*, authorize, and copy the `/exec` URL. Store that URL in a **machine-level** environment variable `NLK_COMPLAINT_SHEET_URL` on the deployment machine (a user-session variable is not inherited by the `S4U` scheduled task), then restart the app. Each new deployment yields a new URL, so redeploying requires updating the variable. The URL is a bearer credential and must never be committed.

**Write token (v6 script, recommended):** in Apps Script → Project settings → Script properties, set `WRITE_TOKEN` to a strong random value and redeploy `tools/complaint-sheet-apps-script.gs` (v6) as a **new** Web App deployment. Set the same value as machine-level `NLK_COMPLAINT_SHEET_TOKEN` and restart the app; v6 rejects any POST without the matching `token`, so the old `/exec` URL cannot write even if it leaks. To cut off an unknown writer immediately: delete/disable the old Web App deployment, deploy v6 to get a fresh `/exec` URL, update `NLK_COMPLAINT_SHEET_URL`, and restart the app. Sending full card/account numbers to Google over HTTPS is an accepted risk.

---

## Project structure

```
NlkFtpReports/
├── Program.cs                        # Entry point, DI registration
├── appsettings.json                  # WatchDirectory
├── Components/
│   ├── App.razor                     # Root HTML, splash screen, global fmcFind JS
│   ├── _Imports.razor                # Global usings
│   ├── Layout/
│   │   └── MainLayout.razor          # Header + theme toggle
│   ├── Pages/
│   │   ├── Dashboard.razor           # 3-panel markup
│   │   └── Dashboard.razor.cs        # Package/entry/tab state, loading, zoom
│   ├── ViewerPanel.razor             # Find bar + virtualized preview markup
│   └── ViewerPanel.razor.cs          # Debounce, windowing, scroll, highlighting
├── Models/
│   ├── OpenTab.cs                    # Open tab state (key, content, loading)
│   └── BinInfo.cs                    # Issuing bank for a BIN prefix
├── Services/
│   ├── IArchiveService.cs            # Interface + records
│   ├── ArchiveService.cs             # UnRAR.exe wrapper + text/listing caches
│   ├── ArchiveWatcherService.cs      # FileSystemWatcher + Downloads scanner
│   ├── SearchService.cs              # Shared search flags (Aa/^w/.*)
│   ├── FindService.cs                # Find state, regex, cached lines, BIN result
│   ├── BinService.cs                 # BIN -> bank lookup (loads Data/bins.csv)
│   └── DiagnosticsEndpoint.cs        # /diagnostics + /health endpoints
├── Data/
│   ├── BANCNET BIN RANGES.csv         # Raw Google Sheets export (authoring source)
│   ├── bins.csv                      # Normalized lookup table (shipped with the app)
│   └── bins.xlsx                     # Excel view with Bin formatted as Text (keeps leading zeros)
├── tools/
│   ├── build-bins.ps1                # Regenerates bins.csv and bins.xlsx from the raw export
│   └── complaint-sheet-apps-script.gs # Web App doPost receiver for the complaint sheet export
└── wwwroot/
    ├── css/app.css                   # All global styles
    ├── favicon.png
    └── nlkLogo.png
```

---

## Data flow

```mermaid
sequenceDiagram
    participant U as User
    participant D as Dashboard
    participant S as ArchiveService
    participant W as UnRAR.exe
    participant Wt as ArchiveWatcher

    U->>D: Click "Load contents"
    D->>S: ListEntriesAsync(path, pwd)
    S->>W: unrar l -p...
    W-->>S: Entry listing (0.14s)
    S-->>D: List<RarEntryInfo>
    D->>D: BuildTree() + FlattenTree()

    U->>D: Click .txt file
    D->>S: ReadTextEntryAsync(path, key, pwd)
    S->>W: unrar p -p... "path" "entry"
    W-->>S: Text content (instant)
    S-->>D: string content
    D->>D: Open tab, cache content

    Note over Wt,D: Watcher (background)
    Wt->>Wt: FileSystemWatcher fires
    Wt->>Wt: Copy file to monthly folder
    Wt-->>D: OnNewArchiveArrived event
    D->>D: RefreshPackages(), ShowToast()
```

### Find flow

```mermaid
sequenceDiagram
    participant U as User
    participant V as ViewerPanel
    participant F as FindService
    participant S as SearchService
    participant B as BinService
    participant J as fmcFind JS

    U->>V: Type in Find bar (oninput)
    V->>V: Update bound text, suppress render, restart 180ms timer
    Note over V: Pause → one real render
    V->>F: DoFind(content, openTabs)
    F->>B: UpdateBin() resolve first 6 digits
    B-->>F: BinInfo (bank / mnemonic / card)
    F->>S: BuildPattern() with current Aa/^w/.* flags
    F->>F: Match lines via cached string[] (ConditionalWeakTable)
    F-->>V: Count, MatchSet, Regex, AllResults (match-centred snippets)
    V->>V: Render only the 160-line window
    V->>J: goToLine(first match) — reveal the hit immediately
    U->>V: Scroll
    V->>J: getViewState + setScrollStatus (no render)
    Note over V: Render only when the window changes
    U->>V: Enter / F3
    V->>J: goToLine (computed pixel offset)
```

---

## Search across all bars

Three search bars share the same `SearchService` singleton:

| Location | Searches | Target |
|---|---|---|
| Sidebar toolbar | Package list | `FileName` + `RelativeDirectory` |
| Contents toolbar | File tree | `Path.GetFileName(entry.Key)` |
| Viewer find bar (per panel) | File content | Full text via server-side `FindService` regex over cached lines |

Toggling Aa/^w/.* in any bar updates all three simultaneously via `SearchService.OnChanged` event.

Result rows show a short snippet centred on the match with the matched text highlighted, and a completed search jumps straight to the first hit. The viewer find bar accepts separated numeric input: `5049-0491-0087-4378`, `5049 0491 0087 4378` and `5049_0491_0087_4378` are all read as `5049049100874378`, and the generated pattern matches both plain and formatted numbers in the file. The typed text stays visible in the box. Ordinary text searches (including hyphenated words) and regex-mode patterns are unchanged.

When the find text contains at least 6 digits (and regex mode is off), `FindService.UpdateBin` resolves the first 6 digits through `BinService` and a badge appears in the **viewer status bar, bottom right**: `BIN 504904 · [ALL] Allied Bank/PNB — Allied Automated Teller Card · Debit`. A floating circular **Links** button at the viewer panel's bottom right opens a popover with the configured `QuickLinks` (POS Complaints and ATM Center Directory), each opening in a new tab; clicking outside closes it. Hovering or focusing the badge opens a styled card upward with the BIN and mnemonic chip on one row, the bank chip on the next, then the muted card name and type chip together; no PAN length is shown. Unmatched BINs show "BIN not found" with the same card style.

---

## Architecture decisions

### Why UnRAR.exe instead of SharpCompress?
SharpCompress v0.38.0 hung indefinitely on these files. v0.49.1 took ~250ms per entry (40 entries = 10s). UnRAR.exe lists 984 entries in 0.14s. WinRAR is installed at `C:\Program Files\WinRAR\`.

### Why code-behind instead of all-in-one-file?
The original `Dashboard.razor` was 923 lines. Splitting into `.razor` (markup) + `.razor.cs` (C#) separates concerns. `ViewerPanel` eliminates the duplicated split-view block. `SearchService` centralizes toggle state instead of duplicating it across three search bars.

### Why singleton SearchService?
The Aa/^w/.* toggles should apply consistently across all search bars. A singleton service with an `OnChanged` event lets all consumers react when a toggle changes, without coupling them to each other.

### Why not extract everything into small components?
The app is feature-complete with a single main page. Over-extracting (PaneSidebar, PaneContents, TreeService) would add navigation overhead without tangible benefit. The current structure keeps markup and its state together in code-behind files.

### Why virtualize the viewer?
A single DREJ report can have ~19,000 lines. Rendering every line as a DOM node made a broad search take seconds and scrolling take over a second. Only a 160-line window (plus 40 lines of overscan) is rendered now; a spacer keeps the scrollbar correct, and `goToLine` scrolls to a computed pixel offset rather than looking up a DOM node.

### Why debounce the find input and cache line splits?
`@bind:event="oninput"` makes Blazor re-render on every keystroke. The automatic render is suppressed and the search is delayed by 180 ms, so a typing burst produces one search and one render. `FindService.LinesFor` caches `Split('\n')` per content string in a `ConditionalWeakTable`, avoiding repeated full parses during search and rendering.

### Why a local BIN CSV instead of Google Sheets or a database?
The BIN sheet is a small, rarely changed reference table and this app is LAN-only with a 180 ms debounced find bar. Querying Google Sheets live would add credentials, internet dependency, rate limits and latency on every keystroke; a database would add a dependency and import tooling for a prefix lookup. `tools/build-bins.ps1` flattens the multi-section sheet (merged cells, multi-line cells, ranges) into `Data/bins.csv`; `BinService` loads it once into a dictionary for O(1) lookups. The sheet stays the authoring source — replace the CSV and restart to refresh, no rebuild needed. Use `Data/bins.xlsx` when viewing the data in Excel: its `Bin` column is formatted as Text so leading zeros (`011300`) are preserved; opening `bins.csv` directly in Excel will coerce them away unless the column is imported as Text.

### Why cache archive reads?
`ReadTextEntryAsync` starts a new `UnRAR.exe` process for each file. Caching extracted text and entry listings means closing and reopening a tab, or re-listing an archive, does not start another process. The listing cache is keyed by the archive's last-write time so the watcher/refresh still sees changes.

---

## Configuration

All modifiable settings are in `appsettings.json` under `NlkFtpSettings`; code keeps the same defaults if a key is removed.

| Setting | Location | Default |
|---|---|---|
| `WatchDirectory` | `appsettings.json:NlkFtpSettings` | `C:\Users\Administrator\Desktop\NLK Reports 2026` |
| `DownloadsDirectory` | `appsettings.json:NlkFtpSettings` | `C:\Users\{user}\Downloads` |
| `BackupDirectory` | `appsettings.json:NlkFtpSettings` | `Backups` relative to the app folder |
| `UnrarPath` | `appsettings.json:NlkFtpSettings` | `C:\Program Files\WinRAR\UnRAR.exe` |
| `BinDataPath` | `appsettings.json:NlkFtpSettings` | `Data\bins.csv` relative to the app folder |
| `AutoOpenPatterns` | `appsettings.json:NlkFtpSettings` | EMV/SALE/CASHOUT report prefixes |
| `QuickLinks` | `appsettings.json:NlkFtpSettings` | POS Complaints / ATM Center Directory sheets |
| `TicketDbPath` | `appsettings.json:NlkFtpSettings` | `Data\tickets.db` relative to the app folder |
| `TicketDateWindowDays` | `appsettings.json:NlkFtpSettings` | `3` — archives within ±3 days of the ticket date |
| `TicketReportPrefixes` | `appsettings.json:NlkFtpSettings` | `DATR`, `DREJ`, `DUNR`, `DABN`, `DTNS` |
| Archive password | `NLK_ARCHIVE_PASSWORD` environment variable | `nlk01` (fallback, warning logged once) |
| Complaint sheet Web App | `NLK_COMPLAINT_SHEET_URL` environment variable | unset — complaint sheet export disabled |

The watcher copies every downloaded `NLK_Reports_*.rar` / `.zip` into `BackupDirectory` so it survives deletion from Downloads. `.rar` files are also copied into the year/month folders and trigger a refresh; `.zip` files are backed up and appear in the package list from the backup folder. The package list deduplicates by filename, preferring the year-folder copy. `.zip` entries are listed/read with built-in `ZipArchive` (no password support); `.rar` uses `UnRAR.exe`.

---

## Development

```bash
# Run (localhost)
dotnet run --project NlkFtpReports --launch-profile http

# Build
dotnet build NlkFtpReports.slnx
```

## Deployment

The live site is served from `C:\NlkFtpReports`, not from the source tree. `Start-Network.bat` in that folder restarts the app with `dotnet NlkFtpReports.dll --urls http://0.0.0.0:5080`; it does **not** rebuild.

Normal startup is automatic: a scheduled task named `NlkFtpReports` triggers at boot and at logon, running `dotnet NlkFtpReports.dll --urls http://0.0.0.0:5080` from `C:\NlkFtpReports` under the current user with the `S4U` logon type (no stored password, local resources only). It uses `IgnoreNew` for multiple instances, restarts on failure, and has no execution time limit. `Start-Network.bat` is now only a manual fallback.

The `app.css` link includes a version query derived from the file's timestamp, so stylesheet changes take effect on a normal reload without a hard refresh.

```powershell
# Stop the running app first — the DLL is locked while it runs.
Get-NetTCPConnection -LocalPort 5080 -State Listen |
    Select-Object -ExpandProperty OwningProcess -Unique |
    ForEach-Object { Stop-Process -Id $_ -Force }

# Publish the current source into the deployment folder.
dotnet publish NlkFtpReports/NlkFtpReports.csproj -c Release -o C:\NlkFtpReports

# Then run C:\NlkFtpReports\Start-Network.bat (or start dotnet directly).
```

Access: `http://localhost:5080` on this machine, `http://172.31.0.152:5080` from other devices on the same Wi-Fi, and `/diagnostics` for process metrics. The Windows Firewall inbound rule "NlkFtpReports 5080" allows port 5080 on all profiles; the site is LAN-only (edge traversal blocked), with no login.

Open items (pinned, not implemented):
- `172.31.0.152` is DHCP and can change. Prefer a DHCP reservation for MAC `64-82-14-33-D0-FD`. The PC name `DESKTOP-7I5S48F` also resolves to the VirtualBox host-only adapter `192.168.56.1`, so it is not a reliable URL from other devices.
- The site is unavailable whenever this laptop is powered off, sleeping, or hibernating. Options deferred: keep it awake, host the published folder on an always-on LAN device, Wake-on-LAN, or cloud hosting (least suitable for card data).

### BSS compare overlay

The ticket detail includes a **Compare in BSS** strip (Date `MM/dd/yyyy` for both Transaction From/To, full unmasked Card, Account, Trace and Amount) with per-field Copy buttons, a **Mark processed** button and a **Show overlay** button. Because a browser window can be closed or replaced while working in the BSS / BancNet Business Support System, a small always-on-top desktop overlay is available instead:

- The app exposes a LAN snapshot at `GET /api/bss-compare` (JSON, or `?format=text` for the overlay: meta line, then Date, Card, Account, Trace, Amount), plus `?ticket=<id>` to resolve any ticket and `?step=-1|1` to move to the previous/next **unprocessed** ticket in the default transaction-date order (starting from the first remaining one when the current ticket is processed; `0 of 0` / `All processed` when none remain). **Not found** tickets are excluded by default; `POST /api/bss-compare/show-not-found` toggles them into the rotation, the `/tickets` table and the navbar count via the shared `BssCompareState.ShowNotFound` flag. Selecting a ticket on `/tickets` or `/tickets/compare` updates the snapshot via `BssCompareState` using the same `TicketEvidencePresenter.BssFields` resolver.
- Run `tools\start-bss-overlay.cmd` once on the Windows desktop where you use BSS. It launches `tools\bss-compare-overlay.ps1` in a WinForms `TopMost` window (no extra software needed) that polls the endpoint every second, stays above BSS regardless of browser tabs, and shows the five lookup values plus `Prev` / `Next` buttons, a **Show not found** toggle and a `(i of total)` position indicator for the remaining tickets. Date, Card, Account and Trace are editable for `NotFound` tickets so the BSS result can be written back; Amount is a copyable read-only lookup value. The 1-second poll leaves in-progress edits alone until the ticket changes or classification succeeds.
- The `×` button **hides the overlay to the system tray** rather than closing it; the tray icon restores it and has an explicit **Exit**. A loopback-only agent on `127.0.0.1:5081` (`-AgentPort` / `NLK_BSS_OVERLAY_AGENT_PORT`) serves `GET /show`, so the **Show overlay** button on `/tickets` restores the window even after it is hidden. If the tray agent has been exited, run `tools\start-bss-overlay.cmd` again.
- Copy from the overlay's buttons or use the global hotkeys while BSS has focus, then `Ctrl+V`:
  - `Ctrl+Alt+D` — Date (From/To)
  - `Ctrl+Alt+C` — Card Number
  - `Ctrl+Alt+A` — Account No
  - `Ctrl+Alt+T` — Trace No
  - `Ctrl+Alt+←` / `Ctrl+Alt+→` — previous / next ticket
- On the same PC as the app, the default endpoint `http://127.0.0.1:5080/api/bss-compare` works as-is. On another LAN PC, copy the `tools\` files there and set `NLK_BSS_COMPARE_URL=http://172.31.0.152:5080/api/bss-compare` (or pass `-Url <endpoint>` to the script / `.cmd`).
- No ticket data is stored by the overlay; it only keeps the last response in memory and reconnects automatically if the app restarts.

#### BSS classification and Payable screenshots

- The overlay has **BSS Amount** and **BSS Trace** fields plus **Payable**, **Successful** and **Reversal** buttons. `POST /api/bss-compare/classify` validates against the matched DATR row:
  - **Payable** requires a BSS amount `> 0` and either DATR amount `0` (the debit exists in BSS but not in DATR) or **no matched report row** (`NotFound` — the transaction is seen in BSS only).
  - **Successful** requires DATR and BSS amounts to match (and BSS trace to match when entered), so no payout is due.
  - **Reversal** needs no DATR amount or BSS amount — for a `NotFound` ticket seen as reversed in BSS, it sets `Remarks = REVERSAL` and `HasReversal = true`, so the ticket table shows **Reversal**, the overlay enables `_REVERSAL_` screenshots, and the sheet's Findings is `REVERSAL`.
- On a `NotFound` ticket, classifying **Payable** also saves the edited Date/Card/Account/Trace and the BSS amount (as the ticket's **Amount**) to the ticket; if the lookup Trace row is blank, the **BSS Trace** value fills `TraceEntered` so it appears in the table and overlay. Entered identifiers are trimmed of leading/trailing whitespace. `Status` stays `NotFound`. The chosen remark (`Payable` / `Successful`) is stored on the ticket and written to **column I (Findings)** of the Kith tab, replacing `pending` / `not found`; column E gets the saved amount. `REVERSAL` stays authoritative when any evidence line is a reversal. Columns K–N stay blank (the payload is 10 cells A–J, so the Apps Script deployment needs no change). If the ticket was already sent, the row is updated in place via `SheetDirty` on the next `/tickets` load.
- The **Screenshot** button (or `Ctrl+Alt+S`) is enabled for **Payable** and **Reversal** tickets. It hides the overlay briefly, captures the full primary screen (not just the foreground window rectangle), reappears and prompts for the subscriber/client name, then saves `<CLIENT>_PAYABLE_<NN>_<MMddyyyy>.png` or `<CLIENT>_REVERSAL_<NN>_<MMddyyyy>.png` to `C:\Users\Administrator\Desktop\POSDWD`, where `<MMddyyyy>` is the ticket's transaction date and `<NN>` is the next 2-digit daily sequence for that client and tag. Windows Snipping Tool is not required. After the local save, the overlay uploads the PNG to the app (`POST /api/bss-compare/screenshot`), which stores one `<TicketId>.png` per ticket in `<app>/Data/screenshots` and records its filename on the ticket. An upload failure never removes the POSDWD file and is reported in the overlay status line.
- After finishing the BSS comparison, click **Mark processed** in the overlay (or `Ctrl+Alt+P`), or **Mark processed** in the `/tickets` compare strip. This stores `BssProcessed` + timestamp via `POST /api/bss-compare/processed`, adds a green **Processed** badge to the ticket row's Remarks column (which also badges **Payable**, **Successful** and **REVERSAL** classifications), and **Hide processed** is on by default in the filter bar. Once a processed ticket has an uploaded screenshot, its `BSS overlay supplied` strip on `/tickets` gets a **View screenshot** button that opens the image in a dialog with **Open full size** (`GET /api/tickets/{id}/screenshot`) and **Change screenshot** (reopens the POSDWD picker to replace it). Processed tickets without a screenshot get an **Attach screenshot** button instead, which lists PNGs in POSDWD with a date/time sort toggle and a side-by-side preview so you can confirm the right capture before clicking **Attach screenshot**. Marking processed in the overlay auto-advances to the next unprocessed ticket; clearing the flag stays on the current ticket.

#### Review-first email intake (Phase 2/3)

- **Fail-closed:** `EmailInbox:Enabled` is `false` by default. To enable on the deployed copy, set `"Enabled": true`, `Host`, `Port` (993), `Username`, `Mailbox` (INBOX), and set `NLK_EMAIL_PASSWORD` (or `NLK_EMAIL_CLIENT_SECRET`) on the hidden `dotnet` process environment. TLS 1.2+ with certificate validation is always on. Invalid config disables only intake and logs a warning; `/health` is unaffected.
- **Sender registry (`Data/senders.json`):** seeded with the 7 operator senders, it supplies the default merchant hint for exact-address matches (display names are never used). Any unseen sender (except automated `no-reply`/`noreply`/`donotreply`/`mailer-daemon` addresses) enters **Awaiting review** with a blank merchant and `Unlisted sender — confirm merchant name before approval`; approval requires a merchant. Edit the file directly or use **Sender registry** in `/new-email-review` (hot-reloads on the next poll without restart). `senders.json` is copied with `PreserveNewest` so deploys do not overwrite operator edits.
- **Gmail inbox tab:** the default **Gmail inbox** tab in `/new-email-review` shows a read-only preview of the 50 most recent Gmail messages across **all senders**, newest first, with `Unread` badges and allowlist merchant chips. Selecting a message shows its body and attached images (without changing its read flag); allowlisted messages offer **Capture for review** to queue them for ticket approval, while others offer **Add to sender registry**.
- **Unseen-only intake and multi-complaint emails:** only **unread** messages are captured (never non-automated read mail); automated `no-reply` alerts are skipped without changing their read flag. A message with multiple complaint blocks becomes **one AwaitingReview item per block** (`<MessageId>#2`, `#3`, …), sharing the same stored images and threading replies to the original `Message-Id`, so each complaint can be approved into its own ticket. To import older, already-read emails, temporarily set `EmailInbox:IncludeSeen=true` and `EmailInbox:MaxMessagesPerPoll` (up to 500), then set `IncludeSeen=false` again. The next poll (default 60 s) queues them into `/new-email-review` without creating a ticket.
- **Review workflow:** open `/new-email-review` (badge in header shows the awaiting count). Inspect the plain-text body and every attached image, confirm or correct the pre-filled fields (card, account, date, trace, amount, account name, merchant), then **Approve ? Create Ticket** or **Reject** with a note. Only approval calls `TicketService.QueueAsync` ? `ProcessPendingAsync`; the poller never creates a ticket. `Message-Id` deduplication prevents duplicates after restarts; failed approvals stay `AwaitingReview` for retry without a duplicate.
- **Screenshot-only / card-image emails:** text-poor emails enter the review queue with a `ParseWarning` ("No transaction fields found; screenshots attached ? enter manually"); the operator reads the attached images (PNG/JPEG/GIF/WebP, magic-byte checked, 10 MB/file, 30 MB/email, max 10 images) and keys the fields manually. Non-image attachments are ignored, never stored or displayed. Images are served only via `/api/email-attachments/{messageId}/{id}` (`no-store`), never from a public/static path.
- **Same-day tickets:** transaction reports for the current day are only available tomorrow. A same-day ticket gets Remarks **For next-day report** (`ReviewReason = AwaitingReports`), sheet Findings `for next-day report`, and stays unprocessed; click **Reprocess** tomorrow, then classify normally.
- **Manual replies:** only tickets created from an email have **Reply to sender** in ticket detail. It pre-fills the matching versioned template from `EmailReplyTemplates` into an editable preview (supports `(BANK MNEMONIC)`, `(DATE)`, the 3-day REVERSAL rule, and `AwaitingReports`), sends through `EmailSmtp` using `NLK_EMAIL_SMTP_PASSWORD` with `In-Reply-To`/`References` set to the original `Message-Id`, and audits `ReplySentUtc`, `ReplyTemplate`, `ReplyMessageId`, `ReplyTo` plus a `TicketEvents` entry. Replies are **never automatic**; SMTP failures allow retry.
- **Diagnostics, backup, rollback:** `/diagnostics/stats` reports intake enabled/disabled, last poll time and error, queue counts and dead-letter reasons. Back up `<app>/Data/tickets.db` together with `<app>/Data/email-attachments` (and `Data/senders.json`). Attachment retention cleanup is manual until configured (`EmailInbox:AttachmentRetentionDays` is reserved). Rollback = set `EmailInbox:Enabled=false` and restart; no schema drop or data loss.
