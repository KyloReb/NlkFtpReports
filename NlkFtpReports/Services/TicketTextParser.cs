using System.Globalization;
using System.Text.RegularExpressions;
using NlkFtpReports.Models;

namespace NlkFtpReports.Services;

/// <summary>One parsed block: either a ticket row or the reason it was skipped.</summary>
public record TicketTextParseResult(TicketSubmitItem? Item, string? Error);

/// <summary>
/// Reads pasted complaint text — either free-form labeled blocks or a
/// tab-separated table copied from Google Sheets / Excel — into the same
/// ticket rows used by manual entry. Blank lines separate free-form blocks;
/// tab-separated rows become one ticket per row. Extra labels/columns are
/// captured for display only; they never drive verification.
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
        "MMMM d,yyyy", "MMMM dd,yyyy",
        "MMM d, yyyy", "MMM d yyyy", "MMM d,yyyy", "MMM dd,yyyy"
    };

    private static readonly string[] CardColumnHeaders =
        { "card number", "card no.", "card no", "card #", "card#", "card" };
    private static readonly string[] AccountColumnHeaders =
        { "account number", "account no.", "account no", "account #", "account#",
          "acct. number", "acct number", "acct. no.", "acct. no", "acct no", "account" };
    private static readonly string[] DateColumnHeaders =
        { "date of transaction", "transaction date", "date of debit", "date" };
    private static readonly string[] AmountColumnHeaders =
        { "amount debited", "amount paid", "amount charged", "amount", "amt" };
    private static readonly string[] NameColumnHeaders =
        { "acct. name", "acct name", "account name", "cardholder's name", "cardholder name", "name" };
    private static readonly string[] MerchantColumnHeaders =
        { "merchant name", "merchant's name", "name of merchant", "merchant" };
    private static readonly string[] TraceColumnHeaders =
        { "trace number", "trace no.", "trace no", "trace #", "trace#", "trace" };

    public static List<TicketTextParseResult> ParseAll(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return new();

        if (TryParseTable(text, out var tableResults))
            return tableResults;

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

    private static bool TryParseTable(string text, out List<TicketTextParseResult> results)
    {
        results = new();
        string[]? headers = null;
        Dictionary<int, string>? map = null;

        foreach (var raw in text.Replace("\r", "").Split('\n'))
        {
            var cells = raw.Split('\t').Select(c => c.Trim()).ToArray();
            if (cells.Length < 2) continue;
            if (cells.All(string.IsNullOrEmpty)) continue;

            if (TryColumnMap(cells, out var detected))
            {
                map = detected;
                headers = cells;
                continue;
            }

            if (map == null || headers == null) continue;
            results.Add(ParseTableRow(headers, map, cells));
        }

        return headers != null;
    }

    private static bool TryColumnMap(string[] headers, out Dictionary<int, string>? map)
    {
        map = null;
        var detected = new Dictionary<int, string>();
        for (var i = 0; i < headers.Length; i++)
        {
            var key = headers[i].TrimEnd(':').Trim().ToLowerInvariant();
            if (key.Length == 0) continue;

            var column = MatchesAny(key, CardColumnHeaders) ? "card"
                : MatchesAny(key, AccountColumnHeaders) ? "account"
                : MatchesAny(key, DateColumnHeaders) ? "date"
                : MatchesAny(key, AmountColumnHeaders) ? "amount"
                : MatchesAny(key, NameColumnHeaders) ? "name"
                : MatchesAny(key, MerchantColumnHeaders) ? "merchant"
                : MatchesAny(key, TraceColumnHeaders) ? "trace"
                : null;
            if (column != null) detected[i] = column;
        }

        var values = detected.Values.ToHashSet();
        if (!values.Contains("date") || !(values.Contains("card") || values.Contains("account")))
            return false;

        map = detected;
        return true;
    }

    private static TicketTextParseResult ParseTableRow(
        string[] headers, Dictionary<int, string> map, string[] cells)
    {
        var item = new TicketSubmitItem();
        var reference = new List<string>();

        for (var i = 0; i < cells.Length; i++)
        {
            var value = cells[i];
            if (value.Length == 0) continue;

            switch (map.TryGetValue(i, out var column) ? column : null)
            {
                case "card":
                    item.CardNumber = IdentifierNormalizer.DigitsOnly(value);
                    break;
                case "account":
                    item.AccountNo = IdentifierNormalizer.DigitsOnly(value);
                    break;
                case "date":
                    if (item.Date == null && TryParseDate(value, out var date))
                        item.Date = date;
                    break;
                case "amount":
                    if (string.IsNullOrWhiteSpace(item.Amount)) item.Amount = value;
                    break;
                case "name":
                    if (string.IsNullOrWhiteSpace(item.AccountName)) item.AccountName = value;
                    break;
                case "merchant":
                    if (string.IsNullOrWhiteSpace(item.MerchantName)) item.MerchantName = value;
                    break;
                case "trace":
                    item.TraceNo = IdentifierNormalizer.DigitsOnly(value);
                    break;
                default:
                    if (i < headers.Length && !string.IsNullOrWhiteSpace(headers[i]))
                        reference.Add($"{headers[i]}: {value}");
                    break;
            }
        }

        if (item.CardNumber.Length == 0 && item.AccountNo.Length == 0)
            return new TicketTextParseResult(null,
                "No card number or account number was found in one pasted table row.");

        if (item.Date == null)
            return new TicketTextParseResult(null,
                "No recognizable date was found in one pasted table row.");

        item.ReferenceText = string.Join("\n", reference);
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
