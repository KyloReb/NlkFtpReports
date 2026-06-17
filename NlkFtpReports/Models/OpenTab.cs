namespace NlkFtpReports.Models;

/// <summary>
/// Represents a single open file tab inside the viewer.
/// </summary>
public class OpenTab
{
    public string Key { get; set; } = "";
    public string FileName { get; set; } = "";
    public bool IsTextFile { get; set; }
    public bool IsLoading { get; set; }
    public string? Content { get; set; }
}
