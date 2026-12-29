using NlkFtpReports.Models;

namespace NlkFtpReports.Services;

/// <summary>All matched lines from one report file, shown together.</summary>
public class EvidenceFileGroup
{
    public string SourceEntry { get; set; } = "";
    public string FileName { get; set; } = "";
    public string Archive { get; set; } = "";
    public List<TicketEvidence> Lines { get; set; } = new();
}

/// <summary>
/// Deterministic ordering and file grouping for the ticket evidence view:
/// auto-opened DATR reports first, then other default reports, then the rest;
/// files are ordered by name and lines by line number.
/// </summary>
public static class TicketEvidencePresenter
{
    public static List<TicketEvidence> Order(IEnumerable<TicketEvidence> evidences) =>
        evidences
            .OrderBy(e => e.IsDefault ? 0 : 1)
            .ThenBy(e => IsDatr(e) ? 0 : 1)
            .ThenBy(e => FileName(e.SourceEntry), StringComparer.OrdinalIgnoreCase)
            .ThenBy(e => e.LineNumber)
            .ToList();

    public static List<EvidenceFileGroup> Group(IEnumerable<TicketEvidence> ordered)
    {
        var groups = new List<EvidenceFileGroup>();
        foreach (var evidence in ordered)
        {
            var last = groups.LastOrDefault();
            if (last != null &&
                string.Equals(last.SourceEntry, evidence.SourceEntry, StringComparison.OrdinalIgnoreCase))
            {
                last.Lines.Add(evidence);
                continue;
            }

            groups.Add(new EvidenceFileGroup
            {
                SourceEntry = evidence.SourceEntry,
                FileName = FileName(evidence.SourceEntry),
                Archive = Path.GetFileName(evidence.SourceArchive.Replace('\\', '/')),
                Lines = new List<TicketEvidence> { evidence }
            });
        }
        return groups;
    }

    /// <summary>
    /// Resolves the evidence line used as the ticket's matched row: prefer any
    /// non-zero transaction amount (non-reversal first, same date as the stored
    /// primary first, then completeness) across all files; when every row is a
    /// 0.00 balance inquiry, keep the most complete row for the same transaction
    /// as the stored primary without merging fields from different lines.
    /// </summary>
    public static TicketEvidence? PrimaryEvidence(IEnumerable<TicketEvidence> evidences)
    {
        var list = evidences.ToList();
        if (list.Count == 0) return null;

        var storedPrimary = list.FirstOrDefault(e => e.IsPrimary) ?? list[0];
        if (!TransactionRowParser.TryParse(storedPrimary.MatchedLine, out var baseRow))
            return storedPrimary;

        var candidates = new List<(TicketEvidence Evidence, TransactionRow Row, int Index)>();
        for (var i = 0; i < list.Count; i++)
        {
            if (!TransactionRowParser.TryParse(list[i].MatchedLine, out var row)) continue;
            candidates.Add((list[i], row, i));
        }

        var withAmount = candidates
            .Where(c => BssClassification.ParseAmount(c.Row.Amount) is { } amount && amount != 0m)
            .OrderBy(c => c.Row.IsReversal ? 1 : 0)
            .ThenBy(c => c.Row.Date == baseRow.Date ? 0 : 1)
            .ThenByDescending(c => TransactionRowParser.Completeness(c.Row))
            .ThenBy(c => c.Index)
            .FirstOrDefault();
        if (withAmount.Evidence != null) return withAmount.Evidence;

        return candidates
            .Where(c => SameTransaction(baseRow, c.Row))
            .OrderByDescending(c => TransactionRowParser.Completeness(c.Row))
            .ThenBy(c => c.Index)
            .Select(c => c.Evidence)
            .FirstOrDefault() ?? storedPrimary;
    }

    public static string? PrimaryLine(IEnumerable<TicketEvidence> evidences) =>
        PrimaryEvidence(evidences)?.MatchedLine;

    /// <summary>
    /// Values needed to compare a ticket in the BSS Dispute Inquiry form:
    /// Date (MM/dd/yyyy), full unmasked card, account, trace and amount. Read
    /// from the resolved matched row first, falling back to entered fields so
    /// tickets with no match still produce usable lookup values.
    /// </summary>
    public static (string Date, string Card, string Account, string Trace, string Amount) BssFields(
        TicketRecord? ticket, TransactionRow? matchedRow)
    {
        var date = matchedRow != null && matchedRow.Date != default
            ? matchedRow.Date
            : ticket?.TransactionDate ?? default;
        var dateText = date != default
            ? date.ToString("MM/dd/yyyy", System.Globalization.CultureInfo.InvariantCulture)
            : "";
        var amount = ticket?.Amount ??
            (matchedRow != null ? BssClassification.ParseAmount(matchedRow.Amount) : null);
        var amountText = amount?.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) ?? "";

        return (
            dateText,
            FirstUnmasked(matchedRow?.Card, ticket?.CardEntered),
            FirstNonBlank(matchedRow?.Account, ticket?.AccountEntered),
            FirstNonBlank(matchedRow?.Trace, ticket?.TraceEntered),
            amountText);
    }

    private static string FirstUnmasked(params string?[] values)
    {
        foreach (var value in values)
        {
            if (string.IsNullOrWhiteSpace(value)) continue;
            if (IdentifierNormalizer.Normalize(value).IsMasked) continue;
            var digits = IdentifierNormalizer.DigitsOnly(value);
            if (digits.Length >= 4 && digits.Any(c => c != '0')) return value.Trim();
        }
        return "";
    }

    private static string FirstNonBlank(params string?[] values)
    {
        foreach (var value in values)
            if (!string.IsNullOrWhiteSpace(value)) return value.Trim();
        return "";
    }

    private static bool SameTransaction(TransactionRow a, TransactionRow b) =>
        a.Date == b.Date && a.Time == b.Time &&
        string.Equals(a.Seq, b.Seq, StringComparison.Ordinal) &&
        string.Equals(a.Trace, b.Trace, StringComparison.Ordinal);

    /// <summary>
    /// Submitted amount, otherwise the first non-zero transaction amount from the
    /// evidence lines (non-reversal rows preferred), falling back to zero if all
    /// evidence rows are zero balance inquiries.
    /// </summary>
    public static decimal? EffectiveAmount(TicketRecord ticket, IEnumerable<TicketEvidence>? evidences = null)
    {
        if (ticket.Amount.HasValue) return Math.Abs(ticket.Amount.Value);

        var lines = new List<string>();
        if (!string.IsNullOrWhiteSpace(ticket.MatchedLine)) lines.Add(ticket.MatchedLine);
        if (evidences != null)
            foreach (var e in Order(evidences))
                if (!string.IsNullOrWhiteSpace(e.MatchedLine)) lines.Add(e.MatchedLine);

        decimal? zero = null;
        decimal? reversal = null;
        foreach (var line in lines)
        {
            if (!TransactionRowParser.TryParse(line, out var row)) continue;
            var amount = BssClassification.ParseAmount(row.Amount);
            if (!amount.HasValue || amount.Value == 0m)
            {
                if (zero == null) zero = 0m;
                continue;
            }
            if (row.IsReversal)
            {
                if (reversal == null) reversal = amount.Value;
                continue;
            }
            return amount.Value;
        }
        return reversal ?? zero;
    }

    /// <summary>Line window around a match, clamped to the file bounds.</summary>
    public static (int Start, int End) SnippetWindow(int line, int totalLines, int radius = 20)
    {
        if (totalLines <= 0) return (0, 0);
        var start = Math.Clamp(line - radius, 1, totalLines);
        var end = Math.Clamp(line + radius, start, totalLines);
        return (start, end);
    }

    private static bool IsDatr(TicketEvidence evidence) =>
        FileName(evidence.SourceEntry).StartsWith("DATR", StringComparison.OrdinalIgnoreCase);

    private static string FileName(string key) =>
        Path.GetFileName(key.Replace('\\', '/'));
}
