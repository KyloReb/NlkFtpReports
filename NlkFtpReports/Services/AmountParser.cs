using System.Globalization;

namespace NlkFtpReports.Services;

/// <summary>
/// Shared amount parsing for pasted complaints and manual entry. Currency
/// marks, separators and parentheses are stripped; the result is positive.
/// </summary>
public static class AmountParser
{
    public static bool TryParse(string? value, out decimal amount)
    {
        amount = 0;
        if (string.IsNullOrWhiteSpace(value)) return false;

        var cleaned = new string(value
            .Where(c => char.IsDigit(c) || c == '.' || c == ',')
            .ToArray())
            .Replace(",", "");

        if (!decimal.TryParse(cleaned, NumberStyles.Number,
                CultureInfo.InvariantCulture, out amount))
            return false;

        amount = Math.Abs(amount);
        return true;
    }
}
