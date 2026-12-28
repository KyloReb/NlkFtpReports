namespace NlkFtpReports.Services;

/// <summary>Stores one BSS overlay screenshot PNG per ticket under Data/screenshots.</summary>
public static class BssScreenshotStore
{
    public const int MaxBytes = 10 * 1024 * 1024;
    private static readonly byte[] PngHeader = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

    /// <summary>Name is only validated, never used to build the stored path.</summary>
    public static bool IsSafeFileName(string? name)
    {
        if (string.IsNullOrEmpty(name) || name.Length > 200 || name[0] is '.' or ' ' ||
            !name.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            return false;
        return !name.Any(c => c < ' ' || c is '/' or '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|');
    }

    public static bool IsPng(ReadOnlySpan<byte> bytes) =>
        bytes.Length >= PngHeader.Length && bytes[..PngHeader.Length].SequenceEqual(PngHeader);

    /// <summary>Returns the full path for a safe filename inside dir, or null.</summary>
    public static string? SafePath(string dir, string? name)
    {
        if (!IsSafeFileName(name)) return null;
        var root = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(Path.Combine(root, name!));
        return full.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? full : null;
    }

    /// <summary>Returns the full path to an existing stored screenshot, or null.</summary>
    public static string? ResolvePath(string dir, string? name)
    {
        var path = SafePath(dir, name);
        return path != null && File.Exists(path) ? path : null;
    }

    public static async Task<string> SaveAsync(string dir, long ticketId, string name, byte[] bytes)
    {
        if (ticketId <= 0 || !IsSafeFileName(name) || bytes.Length == 0 ||
            bytes.Length > MaxBytes || !IsPng(bytes))
            throw new ArgumentException("Invalid screenshot upload.");

        var stored = ticketId + ".png";
        var path = SafePath(dir, stored)!;
        Directory.CreateDirectory(dir);
        await File.WriteAllBytesAsync(path, bytes);
        return stored;
    }
}
