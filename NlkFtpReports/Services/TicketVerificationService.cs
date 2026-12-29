using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using NlkFtpReports.Models;

namespace NlkFtpReports.Services;

/// <summary>
/// Verifies tickets against transaction rows in date-scoped archives.
/// Card number is the primary key; account number is used only when no card
/// was entered (or surfaced as a review candidate when a card fails).
/// Reports matching NlkFtpSettings.AutoOpenPatterns are checked first.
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
        string Before, string After, string Hash, string ArchivePath, string EntryKey,
        bool IsReversal);

    private sealed record Match(Candidate Candidate, Confidence Confidence, string Reason, int Priority = 0);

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

        var patterns = _settings.Value.AutoOpenPatterns ?? new List<AutoOpenPattern>();
        var allCandidates = new List<Candidate>();
        var verified = new List<Match>();
        var needsReview = new List<Match>();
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
                        pkg.FullPath, entryKey, row.IsReversal));
                }
            }

            allCandidates.AddRange(packageCandidates);

            // Default auto-opened reports first; other reports only afterwards.
            foreach (var c in packageCandidates.OrderByDescending(c =>
                         AutoOpenPatternMatcher.IsDefault(c.EntryKey, patterns)))
            {
                if (card.Digits.Length > 0)
                {
                    if (!IdentifierNormalizer.Matches(c.Row.Card, card)) continue;

                    if (trace.Digits.Length > 0 &&
                        !IdentifierNormalizer.MatchesIgnoringLeadingZeros(c.Row.Trace, trace))
                    {
                        needsReview.Add(new Match(c, Confidence.Medium, "TraceMismatch", 2));
                        continue;
                    }

                    if (account.Digits.Length > 0 &&
                        !IdentifierNormalizer.MatchesIgnoringLeadingZeros(c.Row.Account, account))
                    {
                        needsReview.Add(new Match(c, Confidence.Medium, "AccountConflict", 2));
                        continue;
                    }

                    var confidence = card.IsMasked || trace.Digits.Length == 0
                        ? Confidence.Medium : Confidence.High;
                    var reason = card.IsMasked ? "MaskedCard" : "";
                    verified.Add(new Match(c, confidence, reason, c.IsReversal ? 1 : 0));
                }
                else if (account.Digits.Length > 0)
                {
                    if (!IdentifierNormalizer.MatchesIgnoringLeadingZeros(c.Row.Account, account)) continue;

                    if (trace.Digits.Length > 0 &&
                        !IdentifierNormalizer.MatchesIgnoringLeadingZeros(c.Row.Trace, trace))
                    {
                        needsReview.Add(new Match(c, Confidence.Low, "TraceMismatch", 2));
                        continue;
                    }

                    var confidence = trace.Digits.Length > 0 ? Confidence.Medium : Confidence.Low;
                    verified.Add(new Match(c, confidence, "AccountBased", c.IsReversal ? 1 : 0));
                }
            }

            var scope = $"{archivesScanned} archives, {reportsScanned} reports, {rowsScanned} rows";

            // A verified row in a default report is authoritative — stop early.
            if (verified.Any(v => AutoOpenPatternMatcher.IsDefault(v.Candidate.EntryKey, patterns)))
            {
                return Build(verified, TicketStatus.Verified, MatchBasisFor(card), scope, patterns);
            }
        }

        var finalScope = $"{archivesScanned} archives, {reportsScanned} reports, {rowsScanned} rows";

        if (verified.Count > 0)
            return Build(verified, TicketStatus.Verified, MatchBasisFor(card), finalScope, patterns);

        if (needsReview.Count > 0)
            return Build(needsReview, TicketStatus.NeedsReview, MatchBasisFor(card), finalScope, patterns);

        // A card was supplied but no card row matched — never silently fall
        // back to account, but surface account-based candidates for review.
        if (card.Digits.Length > 0 && account.Digits.Length > 0)
        {
            var accountMatches = allCandidates
                .Where(c => AutoOpenPatternMatcher.IsDefault(c.EntryKey, patterns))
                .Where(c => IdentifierNormalizer.MatchesIgnoringLeadingZeros(c.Row.Account, account))
                .Select(c => new Match(c, Confidence.Low, "AccountCandidate"))
                .ToList();

            if (accountMatches.Count == 0)
            {
                accountMatches = allCandidates
                    .Where(c => IdentifierNormalizer.MatchesIgnoringLeadingZeros(c.Row.Account, account))
                    .Select(c => new Match(c, Confidence.Low, "AccountCandidate", 3))
                    .ToList();
            }

            if (accountMatches.Count > 0)
                return Build(accountMatches, TicketStatus.NeedsReview, MatchBasis.Account,
                    finalScope, patterns);
        }

        var awaitingReports = ticketDate == DateTime.Today;
        _logger.LogInformation("No transaction found for ticket date {Date} (window ±{Window}d){Note}",
            ticketDate.ToString("yyyy-MM-dd"), window,
            awaitingReports ? "; today's reports are published tomorrow" : "");

        return new TicketVerificationResult
        {
            Status = TicketStatus.NotFound,
            MatchBasis = MatchBasis.None,
            Confidence = Confidence.Low,
            ReviewReason = awaitingReports ? "AwaitingReports"
                : card.Digits.Length > 0 ? "CardNotFound" : "NotFound",
            SearchedScopes = finalScope
        };
    }

    private static MatchBasis MatchBasisFor(NormalizedIdentifier card) =>
        card.Digits.Length > 0 ? MatchBasis.Card : MatchBasis.Account;

    private static TicketVerificationResult Build(
        List<Match> matches, TicketStatus status, MatchBasis basis,
        string scope, IReadOnlyList<AutoOpenPattern> patterns)
    {
        var ordered = matches
            .OrderBy(m => m.Priority)
            .ThenByDescending(m => AutoOpenPatternMatcher.IsDefault(m.Candidate.EntryKey, patterns))
            .ThenByDescending(m => (int)m.Confidence)
            .ThenByDescending(m => BssClassification.ParseAmount(m.Candidate.Row.Amount) is { } amount && amount != 0m ? 1 : 0)
            .ThenByDescending(m => TransactionRowParser.Completeness(m.Candidate.Row))
            .ThenBy(m => m.Candidate.LineNumber)
            .ToList();

        var evidences = TicketEvidencePresenter.Order(ordered.Select(m => new TicketEvidence
        {
            LineNumber = m.Candidate.LineNumber,
            MatchedLine = m.Candidate.Line,
            HeaderLine = m.Candidate.Header,
            ContextBefore = m.Candidate.Before,
            ContextAfter = m.Candidate.After,
            SourceArchive = m.Candidate.ArchivePath,
            SourceEntry = m.Candidate.EntryKey,
            EntryHash = m.Candidate.Hash,
            Kind = status.ToString(),
            ReviewReason = m.Reason,
            IsDefault = AutoOpenPatternMatcher.IsDefault(m.Candidate.EntryKey, patterns)
        }));

        // Use the same primary row the ticket detail UI selects so the table,
        // expanded evidence and complaint sheet all agree.
        var primary = TicketEvidencePresenter.PrimaryEvidence(evidences)!;
        foreach (var e in evidences) e.IsPrimary = ReferenceEquals(e, primary);
        var best = ordered.FirstOrDefault(m =>
                       m.Candidate.Line == primary.MatchedLine &&
                       m.Candidate.LineNumber == primary.LineNumber &&
                       m.Candidate.EntryKey == primary.SourceEntry)
                   ?? ordered[0];

        return new TicketVerificationResult
        {
            Status = status,
            MatchBasis = basis,
            Confidence = best.Confidence,
            ReviewReason = best.Reason,
            MatchedLine = primary.MatchedLine,
            LineNumber = primary.LineNumber,
            HeaderLine = primary.HeaderLine,
            ContextBefore = primary.ContextBefore,
            ContextAfter = primary.ContextAfter,
            EntryHash = primary.EntryHash,
            SourceArchive = primary.SourceArchive,
            SourceEntry = primary.SourceEntry,
            SearchedScopes = scope,
            Evidences = evidences
        };
    }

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
