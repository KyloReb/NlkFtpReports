namespace NlkFtpReports.Services;

/// <summary>
/// Digits-only identifier value, with a flag indicating that the user
/// supplied a masked value such as ****8725.
/// </summary>
public record NormalizedIdentifier(string Digits, bool IsMasked);

/// <summary>
/// Single source of truth for reading card / account / trace numbers.
/// Mirrors the viewer search bar: every character that is not a digit is
/// ignored, so spaces, tabs, line breaks, dashes and underscores between
/// the digits have no effect. Mask characters are tracked separately so a
/// partially supplied card can still be matched by its known digits.
/// </summary>
public static class IdentifierNormalizer
{
    public const int MaxCardDigits = 19;
    public const int MaxAccountDigits = 20;
    public const int MaxTraceDigits = 12;
    public const int MinMaskedDigits = 4;

    private static readonly char[] MaskCharacters = { '*', 'x', 'X', '•', '●', '?' };

    /// <summary>Strips everything except digits.</summary>
    public static string DigitsOnly(string? value) =>
        string.IsNullOrEmpty(value) ? "" : new string(value.Where(char.IsDigit).ToArray());

    /// <summary>Normalizes an identifier, remembering whether it was masked.</summary>
    public static NormalizedIdentifier Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return new NormalizedIdentifier("", false);

        var isMasked = value.Any(ch => MaskCharacters.Contains(ch));
        return new NormalizedIdentifier(DigitsOnly(value), isMasked);
    }

    /// <summary>
    /// Compares a report value against a ticket identifier. A masked identifier
    /// matches the trailing digits (e.g. ****8725 matches ...5318260057058725).
    /// </summary>
    public static bool Matches(string reportDigits, NormalizedIdentifier identifier)
    {
        var row = DigitsOnly(reportDigits);
        if (identifier.Digits.Length == 0) return false;

        return identifier.IsMasked
            ? identifier.Digits.Length >= MinMaskedDigits &&
              row.EndsWith(identifier.Digits, StringComparison.Ordinal)
            : string.Equals(row, identifier.Digits, StringComparison.Ordinal);
    }

    /// <summary>
    /// Same as Matches, but leading zeros are insignificant — needed for
    /// account/trace numbers that reports print without zero padding.
    /// </summary>
    public static bool MatchesIgnoringLeadingZeros(string reportDigits, NormalizedIdentifier identifier)
    {
        var row = DigitsOnly(reportDigits).TrimStart('0');
        var input = identifier.Digits.TrimStart('0');
        if (input.Length == 0) return false;

        return identifier.IsMasked
            ? input.Length >= MinMaskedDigits && row.EndsWith(input, StringComparison.Ordinal)
            : string.Equals(row, input, StringComparison.Ordinal);
    }

    /// <summary>Displays a number with all but the last four digits hidden.</summary>
    public static string Mask(string digits, int keep = 4)
    {
        var d = DigitsOnly(digits);
        if (d.Length <= keep) return d;
        return new string('•', d.Length - keep) + d[^keep..];
    }
}
