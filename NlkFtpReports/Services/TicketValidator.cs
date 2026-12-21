using NlkFtpReports.Models;

namespace NlkFtpReports.Services;

/// <summary>
/// Business rules for a ticket before it is submitted. Shared by the submit
/// dialog (immediate feedback) and TicketService (authoritative check).
/// </summary>
public static class TicketValidator
{
    public static string? Validate(TicketSubmitItem item)
    {
        var card = IdentifierNormalizer.Normalize(item.CardNumber);
        var account = IdentifierNormalizer.Normalize(item.AccountNo);
        var trace = IdentifierNormalizer.Normalize(item.TraceNo);

        if (card.Digits.Length == 0 && account.Digits.Length == 0)
            return "Enter a card number or an account number.";

        if (!item.Date.HasValue)
            return "Select the transaction date.";

        if (card.IsMasked && card.Digits.Length < IdentifierNormalizer.MinMaskedDigits)
            return $"A masked card number needs at least {IdentifierNormalizer.MinMaskedDigits} digits (e.g. ****8725).";

        if (card.Digits.Length > IdentifierNormalizer.MaxCardDigits)
            return $"Card number has more than {IdentifierNormalizer.MaxCardDigits} digits.";

        if (account.Digits.Length > IdentifierNormalizer.MaxAccountDigits)
            return $"Account number has more than {IdentifierNormalizer.MaxAccountDigits} digits.";

        if (trace.Digits.Length > IdentifierNormalizer.MaxTraceDigits)
            return $"Trace number has more than {IdentifierNormalizer.MaxTraceDigits} digits.";

        return null;
    }
}
