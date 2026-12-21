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
