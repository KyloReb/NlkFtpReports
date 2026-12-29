using NlkFtpReports.Models;

namespace NlkFtpReports.Services;

/// <summary>Best-effort pre-fill for operator review; never creates a ticket.</summary>
public sealed record EmailComplaintParseResult(TicketSubmitItem Item, string? ParseWarning);

/// <summary>
/// Applies the shared TicketTextParser rules to normalized email content,
/// fills MerchantName from the sender registry, and explains any gaps so the
/// operator knows what must be verified (especially when images are attached).
/// </summary>
public static class EmailComplaintParser
{
    public static EmailComplaintParseResult Parse(
        string? bodyText,
        string? bodyHtml,
        SenderRegistry? registry,
        string? senderAddress,
        string conflictPolicy = "PreferSender",
        int maxBodyChars = 100_000,
        int imageCount = 0)
    {
        var normalized = EmailContentNormalizer.Normalize(bodyText, bodyHtml, maxBodyChars);
        var parsed = TicketTextParser.ParseAll(normalized);
        var warnings = new List<string>();

        if (maxBodyChars > 0 &&
            (bodyText?.Length ?? 0) + (bodyHtml?.Length ?? 0) > maxBodyChars)
            warnings.Add($"Email body was truncated at {maxBodyChars} characters; verify against attachments.");

        var item = parsed.FirstOrDefault(r => r.Item != null)?.Item;
        if (item == null)
        {
            item = new TicketSubmitItem();
            warnings.Add(imageCount > 0
                ? "No transaction fields found; screenshots attached — enter manually"
                : "No transaction fields found in email body; enter manually before approval");
            var firstError = parsed.FirstOrDefault(r => r.Error != null)?.Error;
            if (firstError != null) warnings.Add(firstError);
        }
        else if (parsed.Count(r => r.Item != null) > 1)
        {
            warnings.Add("Multiple complaint blocks found; first block pre-filled — verify before approval.");
        }

        if (string.IsNullOrWhiteSpace(item.AccountName))
            item.AccountName = ComplaintSheetRow.ExtractAccountName(item.ReferenceText) ?? "";

        var senderMerchant = registry?.ResolveMerchant(senderAddress);
        if (senderMerchant != null)
        {
            var bodyMerchant = item.MerchantName;
            if (string.IsNullOrWhiteSpace(bodyMerchant))
            {
                item.MerchantName = senderMerchant;
            }
            else if (!string.Equals(bodyMerchant, senderMerchant, StringComparison.OrdinalIgnoreCase))
            {
                var preferBody = string.Equals(conflictPolicy, "PreferBody", StringComparison.Ordinal);
                if (!preferBody) item.MerchantName = senderMerchant;
                var chosen = preferBody ? bodyMerchant : senderMerchant;
                var other = preferBody ? senderMerchant : bodyMerchant;
                warnings.Add($"Merchant conflict: selected '{chosen}', other source says '{other}'; confirm before approval.");
            }
        }

        if (imageCount > 0 && item.Date != null &&
            (item.CardNumber.Length > 0 || item.AccountNo.Length > 0))
            warnings.Add("Attached images require operator inspection; verify pre-filled fields before approval.");

        return new EmailComplaintParseResult(item,
            warnings.Count > 0 ? string.Join(" ", warnings) : null);
    }
}
