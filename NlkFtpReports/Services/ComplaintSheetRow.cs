using System.Globalization;
using System.Text.RegularExpressions;
using NlkFtpReports.Models;

namespace NlkFtpReports.Services;

/// <summary>
/// Maps a processed ticket to the complaint sheet's A-J columns. This is the
/// single definition of that mapping; it reuses TransactionRowParser and the
/// shared BinResolver rather than duplicating their rules.
/// </summary>
public static class ComplaintSheetRow
{
    private static readonly Regex NameLine = new(
        @"^\s*(?:Cardholder'?s?\s+name|Name)\s*:\s*(?<value>.+?)\s*$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>
    /// Pulls the first cardholder name out of the labeled reference lines
    /// captured from a pasted complaint. Null when the client did not send one.
    /// </summary>
    public static string? ExtractAccountName(string? referenceText)
    {
        if (string.IsNullOrWhiteSpace(referenceText)) return null;

        foreach (var line in referenceText.Split('\n'))
        {
            var match = NameLine.Match(line.TrimEnd('\r'));
            if (!match.Success) continue;

            var value = match.Groups["value"].Value.Trim();
            if (value.Length > 0) return value;
        }

        return null;
    }

    /// <summary>
    /// Fills a card or account the user did not enter from the primary
    /// evidence row. Entered values are never overwritten.
    /// </summary>
    public static void FillMissingIdentifiers(TicketRecord ticket)
    {
        var primary = ticket.Evidences.FirstOrDefault(e => e.IsPrimary)
                      ?? ticket.Evidences.FirstOrDefault();
        var line = primary?.MatchedLine ?? ticket.MatchedLine;
        if (string.IsNullOrWhiteSpace(line) ||
            !TransactionRowParser.TryParse(line, out var row)) return;

        if (string.IsNullOrWhiteSpace(ticket.CardEntered) &&
            !string.IsNullOrWhiteSpace(row.Card))
        {
            ticket.CardEntered = row.Card;
            ticket.CardNormalized = IdentifierNormalizer.DigitsOnly(row.Card);
        }

        if (string.IsNullOrWhiteSpace(ticket.AccountEntered) &&
            !string.IsNullOrWhiteSpace(row.Account))
        {
            ticket.AccountEntered = row.Account;
            ticket.AccountNormalized = IdentifierNormalizer.DigitsOnly(row.Account);
        }
    }

    /// <summary>Builds the 10-cell row written by the Apps Script doPost.</summary>
    public static object[] FromTicket(
        TicketRecord ticket,
        IReadOnlyList<TicketEvidence> evidences,
        BinService bins,
        string? accountName)
    {
        var primary = evidences.FirstOrDefault(e => e.IsPrimary) ?? evidences.FirstOrDefault();
        var matchedLine = primary?.MatchedLine ?? ticket.MatchedLine;

        object amount = "";
        if (!string.IsNullOrWhiteSpace(matchedLine) &&
            TransactionRowParser.TryParse(matchedLine, out var row))
        {
            var cleaned = row.Amount.Replace("(", "").Replace(")", "")
                .Replace(",", "").Trim();
            if (decimal.TryParse(cleaned, NumberStyles.Number,
                    CultureInfo.InvariantCulture, out var parsed))
            {
                amount = Math.Abs(parsed);
            }
        }

        var isReversal = ticket.HasReversal || evidences.Any(e =>
            !string.IsNullOrWhiteSpace(e.MatchedLine) &&
            TransactionRowParser.TryParse(e.MatchedLine, out var r) && r.IsReversal);

        var findings = isReversal ? "REVERSAL" : ticket.Status switch
        {
            TicketStatus.NotFound => "not found",
            _ => "pending"
        };

        var mnemonic = BinResolver.Resolve(ticket.CardEntered, bins).Info?.Mnemonic ?? "";

        return new object[]
        {
            "",                                                              // A No. — blank
            "",                                                              // B Merchant's Name — not captured
            ticket.TraceEntered ?? "",                                       // C Trace No
            ticket.TransactionDate.ToString("dd-MMM-yy", CultureInfo.InvariantCulture), // D Transaction Date
            amount,                                                          // E Amount (positive)
            ticket.CardEntered ?? "",                                        // F Card Number
            ticket.AccountEntered ?? "",                                     // G Account Number
            accountName ?? "",                                               // H Account Name
            findings,                                                        // I Findings
            mnemonic                                                         // J Bank mnemonic
        };
    }
}
