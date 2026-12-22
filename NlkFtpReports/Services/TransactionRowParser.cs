using System.Globalization;
using System.Text.RegularExpressions;

namespace NlkFtpReports.Services;

/// <summary>Fields extracted from a transaction row in a DATR-style report.</summary>
public record TransactionRow(
    DateTime Date, string Time, string Seq, string Trace, string Atm,
    string Code, string Account, string Card, string Amount, string Fee,
    bool IsReversal);

/// <summary>
/// Parses the fixed transaction-row layout:
/// DATE/TIME, SEQ NO, TRACE NO, ATM TRACE, TRAN CODE, ACCOUNT NUMBER, CARD NUMBER, …
/// Extra columns (amount, fee, tag, rate, …) are ignored.
/// </summary>
public static class TransactionRowParser
{
    private static readonly Regex RowPattern = new(
        @"(?<date>\d{1,2}/\d{1,2}/\d{4})\s+(?<time>\d{1,2}:\d{1,2}:\d{2})\s+" +
        @"(?<seq>\d+)\s+(?<trace>\d+)\s+(?<atm>\d+)\s+(?<code>\S+)\s+" +
        @"(?<account>[\d_*xX•●?\-]+)\s+(?<card>[\d_*xX•●?\-]+)" +
        @"(?:\s+(?<amount>[\d,.()]+)(?:\s+(?<fee>[\d,.()]+))?)?",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly string[] DateFormats =
        { "M/d/yyyy", "d/M/yyyy", "M/d/yy", "d/M/yy" };

    public static bool TryParse(string line, out TransactionRow row)
    {
        row = default!;
        var match = RowPattern.Match(line);
        if (!match.Success) return false;

        if (!DateTime.TryParseExact(match.Groups["date"].Value, DateFormats,
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            return false;

        var amount = Clean(match.Groups["amount"].Value);
        var fee = Clean(match.Groups["fee"].Value);

        row = new TransactionRow(
            date.Date,
            Clean(match.Groups["time"].Value),
            Clean(match.Groups["seq"].Value),
            Clean(match.Groups["trace"].Value),
            Clean(match.Groups["atm"].Value),
            Clean(match.Groups["code"].Value),
            Clean(match.Groups["account"].Value),
            Clean(match.Groups["card"].Value),
            amount,
            fee,
            amount.StartsWith('(') || fee.StartsWith('('));
        return true;
    }

    /// <summary>
    /// Completeness score used to break ties between evidence rows for the
    /// same transaction: a full unmasked row with amount and fee outranks a
    /// masked or partial row.
    /// </summary>
    public static int Completeness(TransactionRow row)
    {
        var score = 0;
        if (!string.IsNullOrWhiteSpace(row.Amount)) score += 2;
        if (!string.IsNullOrWhiteSpace(row.Fee)) score += 2;
        if (IsCompleteIdentifier(row.Card)) score += 2;
        if (IsCompleteIdentifier(row.Account)) score += 1;
        return score;
    }

    private static bool IsCompleteIdentifier(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        if (IdentifierNormalizer.Normalize(value).IsMasked) return false;
        var digits = IdentifierNormalizer.DigitsOnly(value);
        return digits.Length >= 4 && digits.Any(c => c != '0');
    }

    private static string Clean(string value) => value.Trim();

    public static bool IsHeader(string line) =>
        line.Contains("DATE/TIME", StringComparison.OrdinalIgnoreCase) &&
        line.Contains("CARD NUMBER", StringComparison.OrdinalIgnoreCase);
}
