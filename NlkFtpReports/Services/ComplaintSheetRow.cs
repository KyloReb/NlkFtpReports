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
    /// Aligns the entered card/account/trace with the evidence: fills blanks and
    /// replaces wrong or masked values. The resolved primary row is authoritative;
    /// other evidence rows are only a fallback when it lacks a plausible value.
    /// Leading-zero-only differences are left alone; placeholders like "0" are ignored.
    /// </summary>
    public static void ReconcileIdentifiers(TicketRecord ticket)
    {
        var rows = new List<TransactionRow>();
        var ordered = TicketEvidencePresenter.Order(ticket.Evidences);
        var primaryLine = TicketEvidencePresenter.PrimaryLine(ordered)
                          ?? ticket.MatchedLine;
        TransactionRow? primary = null;
        if (!string.IsNullOrWhiteSpace(primaryLine) &&
            TransactionRowParser.TryParse(primaryLine, out var parsedPrimary))
        {
            primary = parsedPrimary;
            rows.Add(primary);
        }

        foreach (var evidence in ordered)
        {
            if (string.IsNullOrWhiteSpace(evidence.MatchedLine)) continue;
            if (TransactionRowParser.TryParse(evidence.MatchedLine, out var row))
                rows.Add(row);
        }

        if (rows.Count == 0) return;

        var card = Plausible(primary?.Card)
            ?? rows.Select(r => r.Card).Where(IsPlausible)
                .OrderByDescending(v => v.Length).FirstOrDefault();
        if (card != null)
        {
            var entered = IdentifierNormalizer.Normalize(ticket.CardEntered);
            var differs = entered.IsMasked || !string.Equals(
                entered.Digits, IdentifierNormalizer.DigitsOnly(card), StringComparison.Ordinal);
            if (differs)
            {
                ticket.CardEntered = card;
                ticket.CardNormalized = IdentifierNormalizer.DigitsOnly(card);
            }
        }

        var account = Plausible(primary?.Account)
            ?? rows.Select(r => r.Account).Where(IsPlausible)
                .OrderByDescending(v => v.Length).FirstOrDefault();
        if (account != null)
        {
            var entered = IdentifierNormalizer.Normalize(ticket.AccountEntered);
            var matches = entered.Digits.Length > 0 &&
                          IdentifierNormalizer.MatchesIgnoringLeadingZeros(account, entered);
            if (!matches)
            {
                ticket.AccountEntered = account;
                ticket.AccountNormalized = IdentifierNormalizer.DigitsOnly(account);
            }
        }

        var trace = PlausibleTrace(primary?.Trace)
            ?? rows.Select(r => r.Trace).Where(IsPlausibleTrace)
                .OrderByDescending(v => v.Length).FirstOrDefault();
        if (trace != null)
        {
            var entered = IdentifierNormalizer.Normalize(ticket.TraceEntered);
            var matches = entered.Digits.Length > 0 &&
                          IdentifierNormalizer.MatchesIgnoringLeadingZeros(trace, entered);
            if (!matches)
            {
                ticket.TraceEntered = trace;
                ticket.TraceNormalized = IdentifierNormalizer.DigitsOnly(trace);
            }
        }
    }

    private static string? Plausible(string? value) => IsPlausible(value) ? value : null;

    private static bool IsPlausible(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        // Masked report rows only reveal a prefix; a full row elsewhere is
        // preferred over their partial digits.
        if (IdentifierNormalizer.Normalize(value).IsMasked) return false;
        var digits = IdentifierNormalizer.DigitsOnly(value);
        return digits.Length >= 4 && digits.Any(c => c != '0');
    }

    private static string? PlausibleTrace(string? value) => IsPlausibleTrace(value) ? value : null;

    private static bool IsPlausibleTrace(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        var digits = IdentifierNormalizer.DigitsOnly(value);
        return digits.Length >= 3 && digits.Any(c => c != '0');
    }

    /// <summary>Builds the 10-cell row written by the Apps Script doPost.</summary>
    public static object[] FromTicket(
        TicketRecord ticket,
        IReadOnlyList<TicketEvidence> evidences,
        BinService bins,
        string? accountName)
    {
        var matchedLine = TicketEvidencePresenter.PrimaryLine(evidences) ?? ticket.MatchedLine;

        object amount = TicketEvidencePresenter.EffectiveAmount(ticket, evidences) ?? (object)"";

        var isReversal = ticket.HasReversal || evidences.Any(e =>
            !string.IsNullOrWhiteSpace(e.MatchedLine) &&
            TransactionRowParser.TryParse(e.MatchedLine, out var r) && r.IsReversal);

        // REVERSAL stays authoritative; otherwise the BSS classification
        // (Payable / Successful) goes into column I (Findings).
        var findings = isReversal ? "REVERSAL"
            : !string.IsNullOrWhiteSpace(ticket.Remarks) ? ticket.Remarks
            : ticket.ReviewReason == "AwaitingReports" ? "for next-day report"
            : ticket.Status switch
            {
                TicketStatus.NotFound => "not found",
                _ => "pending"
            };

        var mnemonic = BinResolver.Resolve(ticket.CardEntered, bins).Info?.Mnemonic ?? "";

        return new object[]
        {
            "",                                                              // A No. — blank
            ticket.MerchantName ?? "",                                       // B Merchant's Name — from pasted table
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
