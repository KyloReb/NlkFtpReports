namespace NlkFtpReports.Services;

/// <summary>
/// Single definition of a "default auto-opened report" from
/// NlkFtpSettings.AutoOpenPatterns. Shared by the dashboard and ticket
/// verification so both agree on which TXT files are primary.
/// </summary>
public static class AutoOpenPatternMatcher
{
    public static bool Matches(string entryKey, AutoOpenPattern pattern)
    {
        var key = entryKey.Replace('/', '\\');
        if (string.IsNullOrEmpty(pattern.Folder) ||
            !key.Contains(@"\" + pattern.Folder, StringComparison.OrdinalIgnoreCase))
            return false;

        if (!string.IsNullOrEmpty(pattern.SubFolder) &&
            !key.Contains(@"\" + pattern.SubFolder + @"\", StringComparison.OrdinalIgnoreCase))
            return false;

        var fileName = Path.GetFileName(key.Replace('\\', '/'));
        return pattern.Prefixes.Any(p =>
            fileName.StartsWith(p, StringComparison.OrdinalIgnoreCase));
    }

    public static bool IsDefault(string entryKey, IEnumerable<AutoOpenPattern> patterns) =>
        patterns.Any(p => Matches(entryKey, p));
}
