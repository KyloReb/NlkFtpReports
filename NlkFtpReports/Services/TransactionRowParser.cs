using System.Globalization;
using System.Text.RegularExpressions;

namespace NlkFtpReports.Services;

/// <summary>Fields extracted from a transaction row in a DATR-style report.</summary>
public record TransactionRow(DateTime Date, string Trace, string Account, string Card);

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
        @"(?<account>[\d_-]+)\s+(?<card>[\d_-]+)",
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

        row = new TransactionRow(
            date.Date,
            IdentifierNormalizer.DigitsOnly(match.Groups["trace"].Value),
            IdentifierNormalizer.DigitsOnly(match.Groups["account"].Value),
            IdentifierNormalizer.DigitsOnly(match.Groups["card"].Value));
        return true;
    }

    public static bool IsHeader(string line) =>
        line.Contains("DATE/TIME", StringComparison.OrdinalIgnoreCase) &&
        line.Contains("CARD NUMBER", StringComparison.OrdinalIgnoreCase);
}
