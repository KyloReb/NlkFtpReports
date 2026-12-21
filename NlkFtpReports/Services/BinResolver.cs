using NlkFtpReports.Models;

namespace NlkFtpReports.Services;

/// <summary>Shared BIN lookup rule for the viewer find bar and ticket table.</summary>
public record BinLookup(bool HasQuery, BinInfo? Info);

public static class BinResolver
{
    public static BinLookup Resolve(string? value, BinService bins)
    {
        var digits = IdentifierNormalizer.DigitsOnly(value);
        if (digits.Length < 6) return new BinLookup(false, null);
        return new BinLookup(true, bins.Lookup(digits));
    }
}
