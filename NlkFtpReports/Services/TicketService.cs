using Microsoft.Extensions.Options;
using NlkFtpReports.Models;

namespace NlkFtpReports.Services;

/// <summary>
/// Orchestrates ticket submission: validation, duplicate detection,
/// verification and persistence.
/// </summary>
public class TicketService
{
    private readonly TicketDb _db;
    private readonly TicketVerificationService _verification;
    private readonly ILogger<TicketService> _logger;
    private readonly IOptions<NlkFtpSettings> _settings;
    private readonly IArchiveService _archive;
    private readonly ComplaintSheetService _sheet;
    private readonly BinService _bins;
    private readonly BssCompareState _compare;

    public TicketService(
        TicketDb db,
        TicketVerificationService verification,
        ILogger<TicketService> logger,
        IOptions<NlkFtpSettings> settings,
        IArchiveService archive,
        ComplaintSheetService sheet,
        BinService bins,
        BssCompareState compare)
    {
        _db = db;
        _verification = verification;
        _logger = logger;
        _settings = settings;
        _archive = archive;
        _sheet = sheet;
        _bins = bins;
        _compare = compare;
    }

    /// <summary>Reads a small, numbered window of lines around an evidence match.</summary>
    public async Task<List<(int LineNo, string Text)>> GetEvidenceSnippetAsync(
        string archivePath, string entryKey, int lineNumber, int radius = 20)
    {
        if (string.IsNullOrWhiteSpace(archivePath) || string.IsNullOrWhiteSpace(entryKey))
            return new();

        var text = await _archive.ReadTextEntryAsync(archivePath, entryKey);
        if (string.IsNullOrEmpty(text)) return new();

        var lines = text.Split('\n');
        var (start, end) = TicketEvidencePresenter.SnippetWindow(lineNumber, lines.Length, radius);
        var result = new List<(int, string)>();
        for (var i = start; i <= end; i++)
            result.Add((i, lines[i - 1].TrimEnd('\r')));
        return result;
    }

    public Task<List<TicketRecord>> ListAsync() => _db.ListAsync();

    public Task<TicketRecord?> GetAsync(long id) => _db.GetAsync(id);

    /// <summary>Effective display amount per ticket, including evidence-row amounts.</summary>
    public async Task<Dictionary<long, decimal?>> GetDisplayAmountsAsync(IEnumerable<TicketRecord> tickets)
    {
        var evidences = await _db.GetEvidencesByTicketsAsync();
        var result = new Dictionary<long, decimal?>();
        foreach (var ticket in tickets)
        {
            evidences.TryGetValue(ticket.Id, out var lines);
            result[ticket.Id] = TicketEvidencePresenter.EffectiveAmount(ticket, lines);
        }
        return result;
    }

    public Task<int> CountAsync() => _db.CountAsync();

    public Task<int> UnprocessedCountAsync(bool includeNotFound = false) =>
        _db.UnprocessedCountAsync(includeNotFound);

    public Task<int> ProcessedCountAsync() => _db.ProcessedCountAsync();

    /// <summary>Marks or clears a ticket as processed after BSS comparison.</summary>
    public async Task<bool> SetBssProcessedAsync(long id, bool processed)
    {
        var record = await _db.GetAsync(id);
        if (record == null) return false;
        await _db.SetBssProcessedAsync(id, processed);
        record.BssProcessed = processed;
        record.BssProcessedAtUtc = processed ? DateTime.UtcNow : null;
        RaiseChanged();
        return true;
    }

    /// <summary>Records the uploaded BSS screenshot filename for a ticket.</summary>
    public async Task<bool> SetBssScreenshotAsync(long id, string fileName)
    {
        var ok = await _db.SetBssScreenshotAsync(id, fileName);
        if (ok) RaiseChanged();
        return ok;
    }

    /// <summary>PNG captures available in POSDWD for attaching to earlier tickets.</summary>
    public List<BssScreenshotStore.PosdwdFile> ListPosdwdScreenshots() =>
        BssScreenshotStore.ListPosdwdFiles(BssScreenshotStore.PosdwdDir);

    /// <summary>Attaches a POSDWD PNG to a ticket; null means the file was missing or invalid.</summary>
    public async Task<string?> AttachPosdwdScreenshotAsync(long id, string name)
    {
        if (await _db.GetAsync(id) == null) return null;
        try
        {
            var dir = Path.Combine(AppContext.BaseDirectory, "Data", "screenshots");
            var stored = await BssScreenshotStore.AttachFromPosdwdAsync(
                BssScreenshotStore.PosdwdDir, name, dir, id);
            await _db.SetBssScreenshotAsync(id, stored);
            RaiseChanged();
            return stored;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Validates and records the operator's BSS classification for a ticket.
    /// For NotFound tickets, overlay-supplied lookup fields and the BSS amount
    /// are written back so the complaint sheet row is complete.
    /// </summary>
    public async Task<BssClassificationResult> ClassifyBssAsync(
        long id, string classification, decimal? bssAmount, string? bssTrace, BssFieldEdit? fields = null)
    {
        var record = await _db.GetAsync(id);
        if (record == null) return new(false, "", "Ticket not found.");

        var evidences = await GetEvidencesAsync(id);
        var line = TicketEvidencePresenter.PrimaryLine(evidences) ?? record.MatchedLine;
        TransactionRow? row = null;
        if (!string.IsNullOrWhiteSpace(line) && TransactionRowParser.TryParse(line, out var parsed))
            row = parsed;

        var result = BssClassification.Evaluate(classification, row, bssAmount, bssTrace);
        if (result.Ok)
        {
            var editsApplied = fields != null && record.Status == TicketStatus.NotFound;
            if (editsApplied && string.IsNullOrWhiteSpace(fields!.Trace) &&
                !string.IsNullOrWhiteSpace(bssTrace))
                fields = fields with { Trace = bssTrace };
            await _db.SetBssClassificationAsync(
                id, result.Remarks, bssAmount, bssTrace, editsApplied ? fields : null,
                string.Equals(result.Remarks, "REVERSAL", StringComparison.OrdinalIgnoreCase));
            if (_compare.Current is null || _compare.Current.TicketId == id)
                _compare.Set(await _db.GetAsync(id), row);
            RaiseChanged();
        }
        return result;
    }

    public async Task<List<TicketEvidence>> GetEvidencesAsync(long id)
    {
        var patterns = _settings.Value.AutoOpenPatterns ?? new List<AutoOpenPattern>();
        var evidences = await _db.GetEvidencesAsync(id);
        // Derive from the stored path so tickets saved before the IsDefault
        // column existed are ordered correctly too.
        foreach (var evidence in evidences)
            evidence.IsDefault = AutoOpenPatternMatcher.IsDefault(evidence.SourceEntry, patterns);

        var ordered = TicketEvidencePresenter.Order(evidences);
        var primary = TicketEvidencePresenter.PrimaryEvidence(ordered);
        foreach (var evidence in ordered)
            evidence.IsPrimary = ReferenceEquals(evidence, primary);
        return ordered;
    }

    public async Task DeleteAsync(long id)
    {
        await _db.DeleteAsync(id);
        RaiseChanged();
    }

    public async Task ClearAllAsync()
    {
        await _db.ClearAllAsync();
        RaiseChanged();
    }

    private static readonly SemaphoreSlim ProcessingGate = new(1, 1);

    /// <summary>Raised when tickets are added, removed or reprocessed.</summary>
    public static event Action? Changed;

    private static void RaiseChanged() => Changed?.Invoke();

    /// <summary>Stores tickets for later verification. No archive scanning here.</summary>
    public async Task<List<TicketRecord>> QueueAsync(
        IEnumerable<TicketSubmitItem> items, CancellationToken ct = default)
    {
        var batchId = Guid.NewGuid().ToString("N");
        var results = new List<TicketRecord>();

        foreach (var item in items)
        {
            ct.ThrowIfCancellationRequested();

            var dailyNumber = await _db.NextDailyNumberAsync();

            var record = new TicketRecord
            {
                BatchId = batchId,
                DailyNumber = dailyNumber,
                SubmittedAtUtc = DateTime.UtcNow,
                CardEntered = IdentifierNormalizer.DigitsOnly(item.CardNumber),
                CardNormalized = IdentifierNormalizer.DigitsOnly(item.CardNumber),
                AccountEntered = IdentifierNormalizer.DigitsOnly(item.AccountNo),
                AccountNormalized = IdentifierNormalizer.DigitsOnly(item.AccountNo),
                TraceEntered = IdentifierNormalizer.DigitsOnly(item.TraceNo),
                TraceNormalized = IdentifierNormalizer.DigitsOnly(item.TraceNo),
                TransactionDate = item.Date?.Date ?? default,
                Amount = AmountParser.TryParse(item.Amount, out var parsedAmount)
                    ? parsedAmount
                    : null,
                AccountName = !string.IsNullOrWhiteSpace(item.AccountName)
                    ? item.AccountName.Trim()
                    : (ComplaintSheetRow.ExtractAccountName(item.ReferenceText) ?? ""),
                MerchantName = item.MerchantName?.Trim() ?? "",
                Status = TicketStatus.Pending
            };

            var error = TicketValidator.Validate(item);
            if (error != null)
            {
                record.Status = TicketStatus.NeedsReview;
                record.ReviewReason = "Validation";
                record.FailureReason = error;
            }
            else if (await _db.ExistsDuplicateAsync(
                         record.CardNormalized, record.AccountNormalized,
                         record.TransactionDate.ToString("yyyy-MM-dd"),
                         record.TraceNormalized))
            {
                record.Status = TicketStatus.NeedsReview;
                record.ReviewReason = "Duplicate";
                record.FailureReason = "An identical ticket was already submitted.";
            }

            await _db.InsertAsync(record);
            await _db.ReplaceEvidencesAsync(record.Id, record.Evidences);
            results.Add(record);
        }

        RaiseChanged();
        return results;
    }

    /// <summary>Verifies all pending tickets. Called from the tickets page on open.</summary>
    public async Task<int> ProcessPendingAsync(
        IProgress<(long Id, int Done, int Total)>? progress = null,
        CancellationToken ct = default)
    {
        await ProcessingGate.WaitAsync(ct);
        try
        {
            var pending = await _db.ListPendingAsync();
            var done = 0;
            foreach (var record in pending)
            {
                ct.ThrowIfCancellationRequested();

                var item = new TicketSubmitItem
                {
                    CardNumber = record.CardEntered,
                    AccountNo = record.AccountEntered,
                    Date = record.TransactionDate,
                    TraceNo = record.TraceEntered
                };

                await VerifyAndApplyAsync(record, item, ct);
                await _db.ReplaceEvidencesAsync(record.Id, record.Evidences);
                await _db.UpdateAsync(record);
                await SendToSheetIfNeededAsync(record);

                done++;
                progress?.Report((record.Id, done, pending.Count));
            }

            // Retry rows whose update failed on a previous load.
            foreach (var dirty in await _db.ListDirtyAsync())
                await SendToSheetIfNeededAsync(dirty);

            RaiseChanged();
            return done;
        }
        finally
        {
            ProcessingGate.Release();
        }
    }

    public async Task ReprocessAsync(long id)
    {
        var record = await _db.GetAsync(id);
        if (record == null) return;

        var item = new TicketSubmitItem
        {
            CardNumber = record.CardEntered,
            AccountNo = record.AccountEntered,
            Date = record.TransactionDate,
            TraceNo = record.TraceEntered
        };

        var error = TicketValidator.Validate(item);
        if (error != null)
        {
            record.Status = TicketStatus.NeedsReview;
            record.ReviewReason = "Validation";
            record.FailureReason = error;
        }
        else
        {
            await VerifyAndApplyAsync(record, item, default);
        }

        // Reprocessing can change the mapped values (e.g. auto-filled
        // identifiers), so an already-sent ticket must refresh its row.
        if (record.SheetSent) record.SheetDirty = true;

        await _db.ReplaceEvidencesAsync(record.Id, record.Evidences);
        await _db.UpdateAsync(record);
        await SendToSheetIfNeededAsync(record);
        RaiseChanged();
    }

    /// <summary>
    /// Updates the entered fields of an existing ticket, re-verifies it and
    /// updates its existing sheet row in place. Returns null on success or a
    /// validation error message.
    /// </summary>
    public async Task<string?> UpdateEnteredFieldsAsync(long id, TicketEdit edit)
    {
        var record = await _db.GetAsync(id);
        if (record == null) return "Ticket not found.";

        var item = new TicketSubmitItem
        {
            CardNumber = edit.CardNumber,
            AccountNo = edit.AccountNo,
            Date = edit.TransactionDate,
            TraceNo = edit.TraceNo
        };

        var error = TicketValidator.Validate(item);
        if (error != null) return error;

        record.CardEntered = (edit.CardNumber ?? "").Trim();
        record.CardNormalized = IdentifierNormalizer.DigitsOnly(edit.CardNumber);
        record.AccountEntered = (edit.AccountNo ?? "").Trim();
        record.AccountNormalized = IdentifierNormalizer.DigitsOnly(edit.AccountNo);
        record.TraceEntered = (edit.TraceNo ?? "").Trim();
        record.TraceNormalized = IdentifierNormalizer.DigitsOnly(edit.TraceNo);
        record.TransactionDate = edit.TransactionDate?.Date ?? default;
        record.Amount = AmountParser.TryParse(edit.Amount, out var parsedAmount)
            ? parsedAmount
            : null;
        record.AccountName = edit.AccountName ?? "";
        record.MerchantName = edit.MerchantName?.Trim() ?? "";

        if (record.SheetSent) record.SheetDirty = true;

        await VerifyAndApplyAsync(record, item, default);
        await _db.ReplaceEvidencesAsync(record.Id, record.Evidences);
        await _db.UpdateAsync(record);
        await SendToSheetIfNeededAsync(record);
        RaiseChanged();
        return null;
    }

    /// <summary>
    /// Writes an eligible, not-yet-sent ticket to the complaint sheet. Any
    /// failure is logged and swallowed: sheet export must never affect the
    /// verification result, and a failed row remains unsent for the next retry.
    /// </summary>
    private async Task SendToSheetIfNeededAsync(TicketRecord record)
    {
        if (!_sheet.IsConfigured) return;
        if (record.SheetSent && !record.SheetDirty) return;
        if (record.SheetSent && record.SheetRow == 0)
        {
            _logger.LogWarning("Cannot update sheet row for ticket {TicketId}: no recorded row", record.Id);
            return;
        }
        if (record.Status is not (TicketStatus.Verified or TicketStatus.NeedsReview or TicketStatus.NotFound))
            return;

        try
        {
            var evidences = record.Evidences.Count > 0
                ? record.Evidences
                : await GetEvidencesAsync(record.Id);
            var row = ComplaintSheetRow.FromTicket(record, evidences, _bins, record.AccountName);
            var year = record.TransactionDate.Year >= 2000
                ? record.TransactionDate.Year
                : DateTime.Today.Year;

            var targetRow = record.SheetRow;
            var clearYear = targetRow > 0 && record.SheetYear != year ? record.SheetYear : 0;
            var clearRow = clearYear > 0 ? targetRow : 0;

            var result = await _sheet.SendAsync(new[] { row }, year, targetRow, clearYear, clearRow);
            if (result.Ok)
            {
                var writtenRow = result.StartRow > 0 ? result.StartRow : targetRow;
                await _db.MarkSheetSentAsync(record.Id, writtenRow, year);
                record.SheetSent = true;
                record.SheetRow = writtenRow;
                record.SheetYear = year;
                record.SheetDirty = false;
            }
            else
            {
                await _db.MarkSheetDirtyAsync(record.Id);
                record.SheetDirty = true;
                _logger.LogWarning("Complaint sheet send failed for ticket {TicketId}", record.Id);
            }
        }
        catch (Exception ex)
        {
            try { await _db.MarkSheetDirtyAsync(record.Id); } catch { /* best effort */ }
            record.SheetDirty = true;
            _logger.LogError(ex, "Complaint sheet export failed for ticket {TicketId}", record.Id);
        }
    }

    private static void ApplyResult(TicketRecord record, TicketVerificationResult result)
    {
        record.Status = result.Status;
        record.MatchBasis = result.MatchBasis;
        record.Confidence = result.Confidence;
        record.ReviewReason = result.ReviewReason;
        record.MatchedLine = result.MatchedLine;
        record.HeaderLine = result.HeaderLine;
        record.ContextBefore = result.ContextBefore;
        record.ContextAfter = result.ContextAfter;
        record.LineNumber = result.LineNumber;
        record.SourceArchive = result.SourceArchive;
        record.SourceEntry = result.SourceEntry;
        record.EntryHash = result.EntryHash;
        record.SearchedScopes = result.SearchedScopes;
        record.Evidences = result.Evidences;
        ComplaintSheetRow.ReconcileIdentifiers(record);
        record.HasReversal = result.Evidences.Any(e =>
            TransactionRowParser.TryParse(e.MatchedLine, out var row) && row.IsReversal);
        record.FailureReason = result.ReviewReason == "AwaitingReports"
            ? "Today's reports are published tomorrow; reprocess this ticket tomorrow."
            : result.Status == TicketStatus.NotFound
                ? $"No matching transaction ({result.ReviewReason}). Searched {result.SearchedScopes}."
                : null;
    }

    private async Task VerifyAndApplyAsync(
        TicketRecord record, TicketSubmitItem item, CancellationToken ct)
    {
        try
        {
            var result = await _verification.VerifyAsync(item, ct);
            ApplyResult(record, result);
            record.VerifiedAtUtc = DateTime.UtcNow;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Ticket verification failed for {Card}/{Account}",
                IdentifierNormalizer.Mask(record.CardNormalized),
                IdentifierNormalizer.Mask(record.AccountNormalized));
            record.Status = TicketStatus.Failed;
            record.ReviewReason = "VerificationError";
            record.FailureReason = ex.Message;
        }
    }
}
