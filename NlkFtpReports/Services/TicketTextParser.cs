using System.Globalization;
using System.Text.RegularExpressions;
using NlkFtpReports.Models;

namespace NlkFtpReports.Services;

/// <summary>One parsed block: either a ticket row or the reason it was skipped.</summary>
public record TicketTextParseResult(TicketSubmitItem? Item, string? Error);

/// <summary>
/// Reads free-form complaint text (name / amount / account / card / date)
/// into the same ticket rows used by manual entry. Blank lines separate blocks.
/// Extra labels are captured for display only; they never drive verification.
/// </summary>
public static class TicketTextParser
{
    private static readonly Regex BlockSplitter = new(
        @"(?:\r?\n\s*){2,}", RegexOptions.Compiled);

    private static readonly Regex LabeledLine = new(
        @"(?im)^\s*(?<label>[^:\r\n]+?)\s*:\s*(?<value>.*?)\s*$",
        RegexOptions.Compiled);

    // Some complaint formats print the value after the label with whitespace
    // instead of a colon, e.g. "CARD NO. 4748 4422 4009 2927".
    private static readonly Regex SpacedLabelLine = new(
        @"(?im)^\s*(?<label>(?:card|account|trace)\s*(?:number|no\.?|#)|date)\s*(?<value>\S.*?)\s*$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly string[] CardLabels =
        { "card number", "card no.", "card no", "card #", "card#" };

    private static readonly string[] AccountLabels =
        { "account number", "account no.", "account no", "account #", "account#" };

    private static readonly string[] DateLabels =
        { "date and time of transaction", "date of debit", "date" };

    private static readonly string[] TraceLabels =
        { "trace number", "trace no.", "trace no", "trace #", "trace#" };

    private static readonly string[] AmountLabels =
        { "amount", "amount debited", "amount paid", "amount charged" };

    private static readonly string[] DateFormats =
    {
        "MMMM d, yyyy", "MMMM d yyyy", "MMMM dd, yyyy", "MMMM dd yyyy",
        "MMM d, yyyy", "MMM d yyyy"
    };

    public static List<TicketTextParseResult> ParseAll(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return new();

        // A blank line usually separates complaints, but real complaints often
        // contain one before the date line. Merge fragments that have no
        // identifier into the neighbouring block instead of losing them.
        var blocks = new List<string>();
        string? pending = null;

        foreach (var fragment in BlockSplitter.Split(text.Trim())
                     .Select(part => part.Trim())
                     .Where(part => part.Length > 0))
        {
            if (HasIdentifier(fragment))
            {
                blocks.Add(pending == null ? fragment : pending + "\n\n" + fragment);
                pending = null;
            }
            else if (blocks.Count > 0 && HasDate(fragment) && !HasDate(blocks[^1]))
            {
                // A date line after an identifier but before any date belongs
                // to that block (Format 1). If the previous block already has
                // a date, this line starts the next complaint instead.
                blocks[^1] += "\n\n" + fragment;
            }
            else
            {
                pending = pending == null ? fragment : pending + "\n\n" + fragment;
            }
        }

        if (pending != null) blocks.Add(pending);
        return blocks.Select(ParseBlock).ToList();
    }

    private static bool HasIdentifier(string block) =>
        LabeledLine.Matches(block).Cast<Match>().Any(m =>
        {
            var key = m.Groups["label"].Value.Trim().ToLowerInvariant();
            return MatchesAny(key, CardLabels) || MatchesAny(key, AccountLabels);
        });

    private static bool HasDate(string block) =>
        LabeledLine.Matches(block).Cast<Match>().Any(m =>
            MatchesAny(m.Groups["label"].Value.Trim().ToLowerInvariant(), DateLabels));

    private static TicketTextParseResult ParseBlock(string block)
    {
        var item = new TicketSubmitItem();
        var reference = new List<string>();

        var fields = new List<(string Label, string Value)>();
        foreach (var raw in block.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            var match = LabeledLine.Match(line);
            if (!match.Success) match = SpacedLabelLine.Match(line);
            if (!match.Success) continue;
            fields.Add((match.Groups["label"].Value.Trim(), match.Groups["value"].Value.Trim()));
        }

        foreach (var (label, value) in fields)
        {
            var key = label.ToLowerInvariant();

            if (MatchesAny(key, CardLabels))
            {
                item.CardNumber = IdentifierNormalizer.DigitsOnly(value);
            }
            else if (MatchesAny(key, AccountLabels))
            {
                item.AccountNo = IdentifierNormalizer.DigitsOnly(value);
            }
            else if (MatchesAny(key, DateLabels))
            {
                if (item.Date == null && TryParseDate(value, out var date))
                    item.Date = date;
            }
            else if (MatchesAny(key, TraceLabels))
            {
                item.TraceNo = IdentifierNormalizer.DigitsOnly(value);
            }
            else if (MatchesAny(key, AmountLabels))
            {
                if (string.IsNullOrWhiteSpace(item.Amount)) item.Amount = value;
            }
            else
            {
                reference.Add($"{label}: {value}");
            }
        }

        if (item.CardNumber.Length == 0 && item.AccountNo.Length == 0)
            return new TicketTextParseResult(null,
                "No card number or account number was found in one pasted block.");

        if (item.Date == null)
            return new TicketTextParseResult(null,
                "No recognizable date was found in one pasted block.");

        item.ReferenceText = string.Join("\n", reference);
        item.AccountName = ComplaintSheetRow.ExtractAccountName(item.ReferenceText) ?? "";
        return new TicketTextParseResult(item, null);
    }

    private static bool MatchesAny(string key, string[] labels) =>
        labels.Any(label =>
            key.Equals(label, StringComparison.OrdinalIgnoreCase) ||
            key.StartsWith(label + " ", StringComparison.OrdinalIgnoreCase));

    private static bool TryParseDate(string value, out DateTime date)
    {
        var text = value.Split(';')[0].Trim();
        if (DateTime.TryParseExact(text, DateFormats, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out date))
            return true;

        return DateTime.TryParse(text, CultureInfo.InvariantCulture,
            DateTimeStyles.None, out date);
    }
}
