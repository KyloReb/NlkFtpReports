using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using NlkFtpReports.Models;

namespace NlkFtpReports.Services;

/// <summary>
/// Verifies tickets against transaction rows in date-scoped archives.
/// Card number is the primary key; account number is used only when no card
/// was entered (or surfaced as a review candidate when a card fails).
/// </summary>
public class TicketVerificationService
{
    private readonly IArchiveService _archive;
    private readonly IOptions<NlkFtpSettings> _settings;
    private readonly ILogger<TicketVerificationService> _logger;

    public TicketVerificationService(
        IArchiveService archive,
        IOptions<NlkFtpSettings> settings,
        ILogger<TicketVerificationService> logger)
    {
        _archive = archive;
        _settings = settings;
        _logger = logger;
    }

    private sealed record Candidate(
        TransactionRow Row, string Line, int LineNumber, string Header,
        string Before, string After, string Hash, string ArchivePath, string EntryKey);

    public async Task<TicketVerificationResult> VerifyAsync(
        TicketSubmitItem item, CancellationToken ct = default)
    {
        var card = IdentifierNormalizer.Normalize(item.CardNumber);
        var account = IdentifierNormalizer.Normalize(item.AccountNo);
        var trace = IdentifierNormalizer.Normalize(item.TraceNo);
        var ticketDate = item.Date?.Date ?? DateTime.MinValue.Date;

        var window = Math.Max(0, _settings.Value.TicketDateWindowDays);
        var from = ticketDate.AddDays(-window);
        var to = ticketDate.AddDays(window);

        var packages = await _archive.ScanDirectoryAsync(_settings.Value.WatchDirectory);
        // Closest archive first: the exact-date archive is overwhelmingly
        // the right one, so a match normally costs a single extraction pass.
        var scoped = packages.Where(p =>
        {
            var d = GetPackageDate(p);
            return d >= from && d <= to;
        })
        .OrderBy(p => Math.Abs((GetPackageDate(p).Date - ticketDate).TotalDays))
        .ToList();

        var allCandidates = new List<Candidate>();
        var archivesScanned = 0;
        var reportsScanned = 0;
        var rowsScanned = 0;

        var masks = _settings.Value.TicketReportPrefixes
            .Select(p => $"*{p}*.TXT").ToArray();

        foreach (var pkg in scoped)
        {
            ct.ThrowIfCancellationRequested();

            // One extraction pass per archive instead of one process per entry.
            var texts = await _archive.ReadMatchingTextEntriesAsync(pkg.FullPath, masks);
            if (texts == null) continue;
            archivesScanned++;

            var packageCandidates = new List<Candidate>();

            foreach (var (entryKey, text) in texts)
            {
                ct.ThrowIfCancellationRequested();
                if (string.IsNullOrEmpty(text) || !IsReportEntry(entryKey, from, to)) continue;
                reportsScanned++;

                var hash = Convert.ToHexString(
                    SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
                var lines = text.Split('\n');
                var header = lines.FirstOrDefault(TransactionRowParser.IsHeader) ?? "";

                for (var i = 0; i < lines.Length; i++)
                {
                    var line = lines[i].TrimEnd('\r');
                    if (!TransactionRowParser.TryParse(line, out var row)) continue;
                    rowsScanned++;
                    if (row.Date != ticketDate) continue;

                    var before = string.Join("\n", lines
                        .Skip(Math.Max(0, i - 2)).Take(Math.Min(2, i)).Select(x => x.TrimEnd('\r')));
                    var after = string.Join("\n", lines
                        .Skip(i + 1).Take(2).Select(x => x.TrimEnd('\r')));

                    packageCandidates.Add(new Candidate(
                        row, line, i + 1, header, before, after, hash,
                        pkg.FullPath, entryKey));
                }
            }

            allCandidates.AddRange(packageCandidates);
            var scope = $"{archivesScanned} archives, {reportsScanned} reports, {rowsScanned} rows";

            // ── Card-led verification (primary) ──
            if (card.Digits.Length > 0)
            {
                var cardMatches = packageCandidates
                    .Where(c => IdentifierNormalizer.Matches(c.Row.Card, card)).ToList();

                foreach (var c in cardMatches)
                {
                    if (trace.Digits.Length > 0 &&
                        !IdentifierNormalizer.Matches(c.Row.Trace, trace))
                    {
                        return Build(c, TicketStatus.NeedsReview, MatchBasis.Card,
                            Confidence.Medium, "TraceMismatch", scope);
                    }

                    if (account.Digits.Length > 0 &&
                        !IdentifierNormalizer.Matches(c.Row.Account, account))
                    {
                        return Build(c, TicketStatus.NeedsReview, MatchBasis.Card,
                            Confidence.Medium, "AccountConflict", scope);
                    }

                    var confidence = card.IsMasked || trace.Digits.Length == 0
                        ? Confidence.Medium : Confidence.High;
                    var reason = card.IsMasked ? "MaskedCard" : "";
                    return Build(c, TicketStatus.Verified, MatchBasis.Card,
                        confidence, reason, scope);
                }
            }
            // ── Account-led verification (fallback, only when no card) ──
            else if (account.Digits.Length > 0)
            {
                var accountMatches = packageCandidates
                    .Where(c => IdentifierNormalizer.Matches(c.Row.Account, account)).ToList();

                foreach (var c in accountMatches)
                {
                    if (trace.Digits.Length > 0 &&
                        !IdentifierNormalizer.Matches(c.Row.Trace, trace))
                    {
                        return Build(c, TicketStatus.NeedsReview, MatchBasis.Account,
                            Confidence.Low, "TraceMismatch", scope);
                    }

                    var confidence = trace.Digits.Length > 0 ? Confidence.Medium : Confidence.Low;
                    return Build(c, TicketStatus.Verified, MatchBasis.Account,
                        confidence, "AccountBased", scope);
                }
            }
        }

        var finalScope = $"{archivesScanned} archives, {reportsScanned} reports, {rowsScanned} rows";

        // A card was supplied but no card row matched — never silently fall
        // back to account, but surface an account-based candidate for review.
        if (card.Digits.Length > 0 && account.Digits.Length > 0)
        {
            var candidate = allCandidates.FirstOrDefault(c =>
                IdentifierNormalizer.Matches(c.Row.Account, account));
            if (candidate != null)
                return Build(candidate, TicketStatus.NeedsReview, MatchBasis.Account,
                    Confidence.Low, "AccountCandidate", finalScope);
        }

        _logger.LogInformation("No transaction found for ticket date {Date} (window ±{Window}d)",
            ticketDate.ToString("yyyy-MM-dd"), window);

        return new TicketVerificationResult
        {
            Status = TicketStatus.NotFound,
            MatchBasis = MatchBasis.None,
            Confidence = Confidence.Low,
            ReviewReason = card.Digits.Length > 0 ? "CardNotFound" : "NotFound",
            SearchedScopes = finalScope
        };
    }

    private static TicketVerificationResult Build(
        Candidate c, TicketStatus status, MatchBasis basis,
        Confidence confidence, string reason, string scope) => new()
    {
        Status = status,
        MatchBasis = basis,
        Confidence = confidence,
        ReviewReason = reason,
        MatchedLine = c.Line,
        LineNumber = c.LineNumber,
        HeaderLine = c.Header,
        ContextBefore = c.Before,
        ContextAfter = c.After,
        EntryHash = c.Hash,
        SourceArchive = c.ArchivePath,
        SourceEntry = c.EntryKey,
        SearchedScopes = scope
    };

    private static DateTime GetPackageDate(RarPackageInfo pkg) =>
        ArchiveDateParser.TryParseFileNameDate(pkg.FileName, out var parsed)
            ? parsed
            : pkg.LastModified;

    private bool IsReportEntry(string key, DateTime from, DateTime to)
    {
        var name = Path.GetFileName(key.Replace('\\', '/'));
        var prefixes = _settings.Value.TicketReportPrefixes;
        if (prefixes.Length > 0 &&
            !prefixes.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
            return false;

        if (!ArchiveDateParser.TryParseFileNameDate(name, out var date)) return true;
        return date >= from && date <= to;
    }
}
