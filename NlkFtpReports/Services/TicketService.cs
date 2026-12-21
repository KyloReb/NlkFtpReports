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

    public TicketService(
        TicketDb db,
        TicketVerificationService verification,
        ILogger<TicketService> logger,
        IOptions<NlkFtpSettings> settings)
    {
        _db = db;
        _verification = verification;
        _logger = logger;
        _settings = settings;
    }

    public Task<List<TicketRecord>> ListAsync() => _db.ListAsync();

    public async Task<List<TicketEvidence>> GetEvidencesAsync(long id)
    {
        var patterns = _settings.Value.AutoOpenPatterns ?? new List<AutoOpenPattern>();
        var evidences = await _db.GetEvidencesAsync(id);
        // Derive from the stored path so tickets saved before the IsDefault
        // column existed are ordered correctly too.
        foreach (var evidence in evidences)
            evidence.IsDefault = AutoOpenPatternMatcher.IsDefault(evidence.SourceEntry, patterns);

        return TicketEvidencePresenter.Order(evidences);
    }

    public Task DeleteAsync(long id) => _db.DeleteAsync(id);

    public async Task<List<TicketRecord>> SubmitAsync(
        IEnumerable<TicketSubmitItem> items, CancellationToken ct = default)
    {
        var batchId = Guid.NewGuid().ToString("N");
        var results = new List<TicketRecord>();

        foreach (var item in items)
        {
            ct.ThrowIfCancellationRequested();

            var record = new TicketRecord
            {
                BatchId = batchId,
                SubmittedAtUtc = DateTime.UtcNow,
                CardEntered = item.CardNumber ?? "",
                CardNormalized = IdentifierNormalizer.DigitsOnly(item.CardNumber),
                AccountEntered = item.AccountNo ?? "",
                AccountNormalized = IdentifierNormalizer.DigitsOnly(item.AccountNo),
                TraceEntered = item.TraceNo ?? "",
                TraceNormalized = IdentifierNormalizer.DigitsOnly(item.TraceNo),
                TransactionDate = item.Date?.Date ?? default,
                Status = TicketStatus.Failed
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
            else
            {
                await VerifyAndApplyAsync(record, item, ct);
            }

            await _db.InsertAsync(record);
            await _db.ReplaceEvidencesAsync(record.Id, record.Evidences);
            results.Add(record);
        }

        return results;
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

        await _db.ReplaceEvidencesAsync(record.Id, record.Evidences);
        await _db.UpdateAsync(record);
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
        record.FailureReason = result.Status == TicketStatus.NotFound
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
