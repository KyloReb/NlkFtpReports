# NotFound Payable Overlay Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Let a `NotFound` ticket be classified Payable from the BSS overlay, with BSS-sourced lookup fields and amount written back to the ticket, and show Amount in the overlay, compare strip, and ticket table.

**Architecture:** Extend the existing `BssClassification` / `TicketService.ClassifyBssAsync` / `/api/bss-compare` contract, then make the overlay's lookup fields editable and add Amount to the text snapshot. `/tickets` gets a new sortable Amount column backed by the existing `TicketRecord.Amount`.

**Tech Stack:** .NET 9 Blazor Interactive Server, SQLite, xUnit, WinForms PowerShell overlay (`tools/bss-compare-overlay.ps1`).

**Spec:** Approved design in conversation on 2026-12-23 (approach 2: overlay as editor; Amount in overlay lookup rows and `/tickets` compare strip; Amount column on `/tickets`).

## Global Constraints

- Keep `TicketRecord.Status` unchanged when classifying (a `NotFound` ticket stays `NotFound`).
- `BssProcessed`, `Show not found`, and `SheetDirty` in-place update semantics stay intact.
- Only `NotFound` tickets accept overlay field edits; matched tickets keep evidence-backed values.
- Do not add dependencies; do not change the Apps Script payload (still A–J, 10 cells).
- Preserve existing `/api/bss-compare?format=text` meta indices 0–8; append Amount as line 6.

## Review Focus

- Editing overlay fields while the 1-second poll runs must not be overwritten mid-typing.
- A `NotFound` ticket with no BSS amount must still be rejected for Payable.
- Successful classification without a DATR row must still be rejected.
- Saving a classified `NotFound` ticket that was already sent to the sheet must mark `SheetDirty`.
- An invalid date typed in the overlay must not corrupt `TransactionDate`.

## Task 1: Payable without a DATR row + Amount in BssFields

**Files:**
- Modify: `NlkFtpReports/Services/BssClassification.cs`
- Modify: `NlkFtpReports/Services/TicketEvidencePresenter.cs`
- Modify: `NlkFtpReports/Services/BssCompareState.cs`
- Modify: `NlkFtpReports/Program.cs`
- Test: `NlkFtpReports.Tests/SharedHelperTests.cs`

**Interfaces:**
- Produces: `BssClassification.Evaluate(string requested, TransactionRow? datrRow, decimal? bssAmount, string? bssTrace)` — Payable passes when `datrRow == null && bssAmount > 0`.
- Produces: `TicketEvidencePresenter.BssFields(TicketRecord?, TransactionRow?)` returns `(string Date, string Card, string Account, string Trace, string Amount)`.
- Produces: `BssCompareSnapshot(..., string Amount = "")`; text protocol line 6 = Amount.

- [ ] **Step 1: Write failing tests** in `SharedHelperTests.cs`: Payable with `datrRow: null, bssAmount: 9210m` is Ok; with `bssAmount: null` is not; `BssFields` with `ticket.Amount = 4218m` returns `"4218.00"` as fifth element; empty record returns five empty strings; `BssCompareState.Set` snapshot carries Amount.
- [ ] **Step 2: Run `dotnet test --filter FullyQualifiedName~BssClassificationTests|FullyQualifiedName~BssFields|FullyQualifiedName~BssCompareStateTests`** — verify RED.
- [ ] **Step 3: Implement** the rule in `BssClassification.Evaluate`, the 5-tuple in `BssFields`, `Amount` on `BssCompareSnapshot`/`Set`, and line 6 on `/api/bss-compare?format=text`.
- [ ] **Step 4: Run the full test suite** — verify GREEN (update existing tuple assertions).

## Task 2: Persist overlay edits on NotFound classify

**Files:**
- Modify: `NlkFtpReports/Services/TicketService.cs`
- Modify: `NlkFtpReports/Program.cs`
- Test: new `NlkFtpReports.Tests/BssClassifyTests.cs`

**Interfaces:**
- Consumes: `BssClassification.Evaluate` (Task 1).
- Produces: `BssFieldEdit(string? Date, string? Card, string? Account, string? Trace)`; `BssClassificationRequest(long TicketId, string Classification, decimal? BssAmount, string? BssTrace, BssFieldEdit? Fields)`; `TicketService.ClassifyBssAsync(long id, string classification, decimal? bssAmount, string? bssTrace, BssFieldEdit? fields = null)`.

- [ ] **Step 1: Write failing tests** in `BssClassifyTests.cs` using a temp `TicketDb` and `TicketService`: NotFound + Payable + edits persists Card/Account/Date/Trace/Amount/Remarks and marks `SheetDirty` when `SheetSent`; Verified ticket ignores `fields`; invalid date leaves `TransactionDate` unchanged.
- [ ] **Step 2: Run `dotnet test --filter FullyQualifiedName~BssClassifyTests`** — verify RED.
- [ ] **Step 3: Implement** `ClassifyBssAsync` field application (only when `record.Status == TicketStatus.NotFound`), updating via `_db.UpdateAsync`, refreshing `BssCompareState` via the injected state, and raising `Changed`. Wire `Fields` in `Program.cs`.
- [ ] **Step 4: Run full test suite** — verify GREEN.

## Task 3: Overlay editor, compare strip Amount, ticket table Amount column

**Files:**
- Modify: `tools/bss-compare-overlay.ps1`
- Modify: `NlkFtpReports/Components/TicketBssStrip.razor`
- Modify: `NlkFtpReports/Components/Pages/Tickets.razor`
- Modify: `NlkFtpReports/Components/Pages/Tickets.razor.cs`

- [ ] **Step 1: Add Amount to `TicketBssStrip.razor`** using `Fields.Amount` with the existing Copy pattern.
- [ ] **Step 2: Add sortable Amount column to `Tickets.razor(.cs)`**: header button (`SortBy("amount")`), cell (`t.Amount.HasValue ? FormattedAmount(...) : "—"`), `SortedTickets` case, `colspan` 11 → 12, CSV `Amount`.
- [ ] **Step 3: Update overlay**: 5 editable lookup rows (Date/Card/Account/Trace/Amount) with Copy buttons, `_fieldsDirty` poll guard, 6th text line parsing, Classify POST including edited fields.
- [ ] **Step 4: Verify** `dotnet build --nologo` and PowerShell parse check on the overlay script (`[System.Management.Automation.Language.Parser]::ParseFile`).

## Task 4: Docs

**Files:** Modify `CODE_MAP.md`, `README.md`, `PRODUCT.md`.
- [ ] Update component/service inventories, BSS overlay/classification description, and ticket table column list; run `dotnet test --nologo -v q` one final time.
