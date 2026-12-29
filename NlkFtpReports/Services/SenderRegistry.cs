using System.Text.Json;
using NlkFtpReports.Models;

namespace NlkFtpReports.Services;

/// <summary>One enabled sender → merchant mapping from Data\senders.json.</summary>
public sealed record SenderEntry(string Email, string Merchant);

/// <summary>
/// Operator-editable exact-address allowlist. Hot-reloads on file change before
/// each poll; display names are never used for identity.
/// </summary>
public sealed class SenderRegistry
{
    public const int MaxSenders = 100;
    public const int MaxMerchantChars = 120;

    private readonly string _path;
    private readonly ILogger<SenderRegistry>? _logger;
    private readonly object _sync = new();
    private DateTime _lastWriteUtc = DateTime.MinValue;
    private bool _fileExisted;
    private List<SenderEntry> _entries = new();
    private List<string> _warnings = new();

    public SenderRegistry(string path, ILogger<SenderRegistry>? logger = null)
    {
        _path = Path.IsPathRooted(path) ? path : Path.Combine(AppContext.BaseDirectory, path);
        _logger = logger;
    }

    public string RegistryPath => _path;

    /// <summary>Warnings from the most recent reload (skipped rows, caps, parse errors).</summary>
    public IReadOnlyList<string> LastWarnings
    {
        get { lock (_sync) return _warnings; }
    }

    public IReadOnlyList<SenderEntry> Load()
    {
        lock (_sync)
        {
            var exists = File.Exists(_path);
            var stamp = exists ? File.GetLastWriteTimeUtc(_path) : DateTime.MinValue;
            if (exists == _fileExisted && stamp == _lastWriteUtc)
                return _entries;

            _fileExisted = exists;
            _lastWriteUtc = stamp;
            ReloadLocked();
            return _entries;
        }
    }

    /// <summary>Returns the merchant for an exact enabled sender address, or null.</summary>
    public string? ResolveMerchant(string? address)
    {
        if (string.IsNullOrWhiteSpace(address)) return null;
        var normalized = address.Trim().ToLowerInvariant();
        return Load().FirstOrDefault(e => e.Email == normalized)?.Merchant;
    }

    private void ReloadLocked()
    {
        var warnings = new List<string>();
        var entries = new List<SenderEntry>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        if (!_fileExisted)
        {
            warnings.Add($"Sender registry not found at {_path}; intake is closed.");
        }
        else
        {
            try
            {
                var rows = JsonSerializer.Deserialize<List<SenderRow>>(File.ReadAllText(_path));
                if (rows == null)
                {
                    warnings.Add("Sender registry is empty or invalid JSON.");
                }
                else
                {
                    foreach (var row in rows)
                    {
                        if (row == null || !row.Enabled) continue;
                        var email = (row.Email ?? "").Trim().ToLowerInvariant();
                        if (!IsValidAddress(email))
                        {
                            warnings.Add($"Skipped malformed sender address: '{row.Email}'.");
                            continue;
                        }
                        if (seen.Contains(email))
                        {
                            warnings.Add($"Skipped duplicate sender: '{email}'.");
                            continue;
                        }
                        var merchant = (row.Merchant ?? "").Trim();
                        if (merchant.Length == 0)
                        {
                            warnings.Add($"Skipped sender without merchant: '{email}'.");
                            continue;
                        }
                        seen.Add(email);
                        if (merchant.Length > MaxMerchantChars)
                        {
                            warnings.Add($"Truncated merchant for '{email}' to {MaxMerchantChars} chars.");
                            merchant = merchant[..MaxMerchantChars];
                        }
                        if (entries.Count >= MaxSenders)
                        {
                            warnings.Add($"Sender cap {MaxSenders} reached; skipped '{email}'.");
                            continue;
                        }
                        entries.Add(new SenderEntry(email, merchant));
                    }
                }
            }
            catch (Exception ex) when (ex is JsonException or IOException)
            {
                warnings.Add($"Sender registry read failed: {ex.GetType().Name}; intake is closed.");
                entries.Clear();
            }
        }

        var before = _entries.Select(e => e.Email).ToHashSet(StringComparer.Ordinal);
        var after = entries.Select(e => e.Email).ToHashSet(StringComparer.Ordinal);
        _entries = entries;
        _warnings = warnings;

        foreach (var w in warnings) _logger?.LogWarning("{Warning}", w);
        if (before.SetEquals(after)) return;

        _logger?.LogInformation("Sender registry reloaded: {Count} enabled senders; added {Added}, removed {Removed}",
            entries.Count, after.Except(before).Count(), before.Except(after).Count());
    }

    private static bool IsValidAddress(string email)
    {
        var at = email.IndexOf('@');
        return at > 0 && at < email.Length - 1 &&
               email.IndexOf('@', at + 1) < 0 &&
               !email.Any(char.IsWhiteSpace);
    }

    private sealed class SenderRow
    {
        public string? Email { get; set; }
        public string? Merchant { get; set; }
        public bool Enabled { get; set; } = true;
        public string? Notes { get; set; }
    }
}
