using System.Net;
using System.Text.RegularExpressions;

namespace NlkFtpReports.Services;

/// <summary>
/// Converts an email body to safe plain text for review: strips HTML markup,
/// scripts, styles, hidden elements and remote images, trims quoted history,
/// and caps length. HTML is never rendered in the UI.
/// </summary>
public static class EmailContentNormalizer
{
    private static readonly Regex HasHtmlTag = new(@"(?i)<\s*[a-z/!][^>]*>", RegexOptions.Compiled);
    private static readonly Regex Comments = new(@"(?s)<!--.*?-->", RegexOptions.Compiled);
    private static readonly Regex ScriptOrStyle = new(@"(?is)<(script|style)\b[^>]*>.*?</\1>", RegexOptions.Compiled);
    private static readonly Regex HiddenElements = new(
        @"(?is)<(?<tag>[a-z][a-z0-9]*)\b(?=[^>]*(?:display\s*:\s*none|visibility\s*:\s*hidden))[^>]*>.*?</\k<tag>>",
        RegexOptions.Compiled);
    private static readonly Regex Images = new(@"(?is)<img\b[^>]*>", RegexOptions.Compiled);
    private static readonly Regex BlockBreaks = new(
        @"(?i)</(?:p|div|tr|td|th|li|h[1-6]|table|blockquote)\s*>|<br\s*/?>", RegexOptions.Compiled);
    private static readonly Regex Tags = new(@"(?s)<[^>]+>", RegexOptions.Compiled);
    private static readonly Regex QuotedOn = new(@"(?im)^\s*On .+ wrote:\s*$", RegexOptions.Compiled);
    private static readonly Regex OriginalMessage = new(
        @"(?im)^\s*-{2,}\s*Original Message\s*-{2,}\s*$", RegexOptions.Compiled);

    public static string Normalize(string? bodyText, string? bodyHtml, int maxBodyChars = 100_000)
    {
        var raw = !string.IsNullOrWhiteSpace(bodyText) && !HasHtmlTag.IsMatch(bodyText)
            ? bodyText
            : bodyHtml ?? bodyText ?? "";

        if (HasHtmlTag.IsMatch(raw))
            raw = HtmlToPlainText(raw);

        raw = raw.Replace("\r\n", "\n").Replace('\r', '\n');

        var quoteStart = QuotedOn.Match(raw);
        if (!quoteStart.Success) quoteStart = OriginalMessage.Match(raw);
        if (quoteStart.Success) raw = raw[..quoteStart.Index];

        var lines = raw.Split('\n')
            .Where(line => !line.TrimStart().StartsWith('>'))
            .Select(line => line.TrimEnd());
        var text = string.Join("\n", lines).Trim();

        if (maxBodyChars > 0 && text.Length > maxBodyChars)
            text = text[..maxBodyChars] + "\n[truncated]";

        return text;
    }

    private static string HtmlToPlainText(string html)
    {
        var text = Comments.Replace(html, " ");
        text = ScriptOrStyle.Replace(text, " ");
        text = HiddenElements.Replace(text, " ");
        text = Images.Replace(text, " ");
        text = BlockBreaks.Replace(text, "\n");
        text = Tags.Replace(text, " ");
        return WebUtility.HtmlDecode(text);
    }
}
