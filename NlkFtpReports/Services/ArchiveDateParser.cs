using System.Globalization;
using System.Text.RegularExpressions;

namespace NlkFtpReports.Services;

/// <summary>
/// Single source of truth for the MM-dd-yyyy date embedded in archive and
/// report filenames (e.g. NLK_Reports_01-31-2026.rar).
/// </summary>
public static class ArchiveDateParser
{
    private static readonly Regex DatePattern = new(
        @"(\d{2})-(\d{2})-(\d{4})", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static bool TryParseFileNameDate(string? value, out DateTime date)
    {
        date = default;
        if (string.IsNullOrEmpty(value)) return false;

        var match = DatePattern.Match(value);
        if (!match.Success) return false;

        var text = $"{match.Groups[3].Value}-{match.Groups[1].Value}-{match.Groups[2].Value}";
        if (!DateTime.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var parsed))
            return false;

        date = parsed;
        return true;
    }
}
