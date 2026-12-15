using System.Text;
using NlkFtpReports.Models;

namespace NlkFtpReports.Services;

/// <summary>
/// Loads the normalized BIN table (Data/bins.csv) once at startup and provides
/// O(1) issuing-bank lookups by the first digits of a card number.
///
/// The data is intentionally local: the app is LAN-only and the find bar
/// debounces at 180 ms, so a Google Sheets API call per keystroke would be
/// slow, require credentials and fail when there is no internet. The Google
/// Sheet remains the authoring source; tools/build-bins.ps1 refreshes the CSV.
/// </summary>
public class BinService
{
    private readonly ILogger<BinService> _logger;
    private readonly Dictionary<string, BinInfo> _bins = new(StringComparer.Ordinal);
    private readonly Dictionary<string, BinInfo> _shortBins = new(StringComparer.Ordinal);

    public int Count => _bins.Count + _shortBins.Count;

    public BinService(ILogger<BinService> logger, IConfiguration configuration)
    {
        _logger = logger;

        var configured = configuration["NlkFtpSettings:BinDataPath"];
        var path = string.IsNullOrWhiteSpace(configured)
            ? Path.Combine(AppContext.BaseDirectory, "Data", "bins.csv")
            : Path.IsPathRooted(configured)
                ? configured
                : Path.Combine(AppContext.BaseDirectory, configured);

        Load(path);
    }

    private void Load(string path)
    {
        if (!File.Exists(path))
        {
            _logger.LogWarning("BIN table not found at {Path}; BIN lookups are disabled", path);
            return;
        }

        try
        {
            var loaded = 0;
            // Allow other readers/writers (e.g. antivirus or a concurrent
            // publish) to hold the file while we read it.
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8,
                detectEncodingFromByteOrderMarks: true);
            foreach (var columns in ReadCsv(reader.ReadToEnd()))
            {
                if (columns.Length < 2) continue;
                var bin = columns[0].Trim();
                if (bin.Length == 0 || bin == "Bin") continue; // header

                var info = new BinInfo
                {
                    Bin = bin,
                    Bank = Cell(columns, 1),
                    Mnemonic = Cell(columns, 2),
                    CardName = Cell(columns, 3),
                    CardType = Cell(columns, 4),
                    Section = Cell(columns, 5)
                };

                // Source BINs with fewer than 6 digits are kept separately and
                // matched as prefixes of the searched number (e.g. 02018).
                if (bin.Length >= 6) _bins.TryAdd(bin, info);
                else _shortBins.TryAdd(bin, info);
                loaded++;
            }

            _logger.LogInformation("Loaded {Count} BIN prefixes from {Path}", loaded, path);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to load BIN table from {Path}; BIN lookups are disabled", path);
        }
    }

    private static string Cell(string[] columns, int index) =>
        index < columns.Length ? columns[index].Trim() : "";

    /// <summary>
    /// Finds the issuing bank for a searched value. The first 6 digits are the
    /// BIN; shorter source prefixes (4-5 digits) are tried as a fallback.
    /// </summary>
    public BinInfo? Lookup(string text)
    {
        if (string.IsNullOrEmpty(text) || Count == 0) return null;

        var digits = new string(text.Where(char.IsDigit).ToArray());
        if (digits.Length < 4) return null;

        if (digits.Length >= 6 && _bins.TryGetValue(digits[..6], out var match))
            return match;

        for (var len = Math.Min(5, digits.Length); len >= 4; len--)
        {
            if (_shortBins.TryGetValue(digits[..len], out var shortMatch))
                return shortMatch;
        }

        return null;
    }

    /// <summary>Minimal RFC 4180 reader; handles quoted commas and embedded newlines.</summary>
    private static IEnumerable<string[]> ReadCsv(string text)
    {
        var row = new List<string>();
        var field = new StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                    else inQuotes = false;
                }
                else field.Append(c);
            }
            else
            {
                switch (c)
                {
                    case '"': inQuotes = true; break;
                    case ',': row.Add(field.ToString()); field.Clear(); break;
                    case '\r': break;
                    case '\n':
                        row.Add(field.ToString());
                        field.Clear();
                        yield return row.ToArray();
                        row.Clear();
                        break;
                    default: field.Append(c); break;
                }
            }
        }

        if (field.Length > 0 || row.Count > 0)
        {
            row.Add(field.ToString());
            yield return row.ToArray();
        }
    }
}
