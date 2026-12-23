using System.Globalization;

namespace NlkFtpReports.Services;

public sealed record BssClassificationResult(bool Ok, string Remarks, string Message);

/// <summary>
/// Decides Payable vs Successful from the matched DATR row and the operator's
/// BSS amount/trace. Payable: DATR amount is 0 while BSS shows an amount.
/// Successful: DATR has the same trace and amount as BSS, so no payout is due.
/// </summary>
public static class BssClassification
{
    public static decimal? ParseAmount(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var cleaned = value.Replace("(", "").Replace(")", "").Replace(",", "").Trim();
        return decimal.TryParse(cleaned, NumberStyles.Number,
            CultureInfo.InvariantCulture, out var parsed) ? parsed : null;
    }

    public static BssClassificationResult Evaluate(
        string requested, TransactionRow? datrRow, decimal? bssAmount, string? bssTrace)
    {
        var datrAmount = datrRow == null ? null : ParseAmount(datrRow.Amount);
        var kind = (requested ?? "").Trim();

        if (string.Equals(kind, "Payable", StringComparison.OrdinalIgnoreCase))
        {
            if (!bssAmount.HasValue || bssAmount.Value <= 0m)
                return new(false, "", "Enter the BSS amount (> 0) before marking Payable.");
            if (datrAmount == null)
                return new(true, "Payable", "Payable — no report match; BSS has an amount.");
            if (datrAmount.Value != 0m)
                return new(false, "", $"DATR amount is {datrRow!.Amount}, not 0; Payable requires a zero DATR amount.");
            return new(true, "Payable", "Payable — DATR amount is 0 and BSS has an amount.");
        }

        if (string.Equals(kind, "Successful", StringComparison.OrdinalIgnoreCase))
        {
            if (datrAmount == null || !bssAmount.HasValue)
                return new(false, "", "Both DATR and BSS amounts are required for Successful.");
            if (datrAmount.Value <= 0m)
                return new(false, "", "Successful requires a non-zero matching amount.");
            if (datrAmount.Value != bssAmount.Value)
                return new(false, "", $"Amounts differ (DATR {datrRow!.Amount}, BSS {bssAmount.Value}); not Successful.");
            if (!string.IsNullOrWhiteSpace(bssTrace) && datrRow != null &&
                !IdentifierNormalizer.MatchesIgnoringLeadingZeros(
                    datrRow.Trace, IdentifierNormalizer.Normalize(bssTrace)))
                return new(false, "", $"Trace differs (DATR {datrRow.Trace}, BSS {bssTrace}); not Successful.");
            return new(true, "Successful", "Successful — DATR trace and amount match BSS.");
        }

        if (string.Equals(kind, "Reversal", StringComparison.OrdinalIgnoreCase))
            return new(true, "REVERSAL", "Reversal — confirmed in BSS.");

        return new(false, "", "Choose Payable, Successful or Reversal.");
    }
}
