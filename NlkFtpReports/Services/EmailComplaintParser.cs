using NlkFtpReports.Models;

namespace NlkFtpReports.Services;

/// <summary>Best-effort pre-fill for operator review; never creates a ticket.</summary>
public sealed record EmailComplaintParseResult(TicketSubmitItem Item, string? ParseWarning);

/// <summary>
/// Applies the shared TicketTextParser rules to normalized email content,
/// fills MerchantName from the sender registry, and explains any gaps so the
/// operator knows what must be verified (especially when images are attached).
/// One email may yield several parsed complaint blocks, each reviewed separately.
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
        var results = ParseAll(bodyText, bodyHtml, registry, senderAddress,
            conflictPolicy, maxBodyChars, imageCount);
        var warnings = results.Select(r => r.ParseWarning)
            .Where(w => !string.IsNullOrWhiteSpace(w)).ToList();
        if (results.Count > 1)
            warnings.Add($"Multiple complaint blocks found ({results.Count}); first block pre-filled — verify before approval.");
        return new EmailComplaintParseResult(results[0].Item,
            warnings.Count > 0 ? string.Join(" ", warnings) : null);
    }

    /// <summary>Returns one pre-filled TicketSubmitItem per complaint block (at least one).</summary>
    public static IReadOnlyList<EmailComplaintParseResult> ParseAll(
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
        var global = new List<string>();
        if (maxBodyChars > 0 &&
            (bodyText?.Length ?? 0) + (bodyHtml?.Length ?? 0) > maxBodyChars)
            global.Add($"Email body was truncated at {maxBodyChars} characters; verify against attachments.");

        var items = parsed.Where(r => r.Item != null).Select(r => r.Item!).ToList();
        var senderMerchant = registry?.ResolveMerchant(senderAddress);

        if (items.Count == 0)
        {
            var item = new TicketSubmitItem();
            var warnings = new List<string>(global)
            {
                imageCount > 0
                    ? "No transaction fields found; screenshots attached — enter manually"
                    : "No transaction fields found in email body; enter manually before approval"
            };
            var firstError = parsed.FirstOrDefault(r => r.Error != null)?.Error;
            if (firstError != null) warnings.Add(firstError);
            ApplyMerchant(item, senderMerchant, conflictPolicy, warnings);
            return new[] { new EmailComplaintParseResult(item, string.Join(" ", warnings)) };
        }

        var results = new List<EmailComplaintParseResult>();
        foreach (var item in items)
        {
            var warnings = new List<string>(global);
            if (string.IsNullOrWhiteSpace(item.AccountName))
                item.AccountName = ComplaintSheetRow.ExtractAccountName(item.ReferenceText) ?? "";
            ApplyMerchant(item, senderMerchant, conflictPolicy, warnings);
            if (imageCount > 0 && item.Date != null &&
                (item.CardNumber.Length > 0 || item.AccountNo.Length > 0))
                warnings.Add("Attached images require operator inspection; verify pre-filled fields before approval.");
            results.Add(new EmailComplaintParseResult(item,
                warnings.Count > 0 ? string.Join(" ", warnings) : null));
        }
        return results;
    }

    private static void ApplyMerchant(
        TicketSubmitItem item, string? senderMerchant, string conflictPolicy, List<string> warnings)
    {
        if (senderMerchant == null)
        {
            warnings.Add("Unlisted sender — confirm merchant name before approval.");
            return;
        }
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
}
