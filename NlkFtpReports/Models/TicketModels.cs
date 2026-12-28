namespace NlkFtpReports.Models;

public enum TicketStatus
{
    Pending,
    Verified,
    NeedsReview,
    NotFound,
    Failed
}

public enum MatchBasis
{
    None,
    Card,
    Account
}

public enum Confidence
{
    Low,
    Medium,
    High
}

/// <summary>
/// A persisted ticket submission with the evidence captured at verification time.
/// </summary>
public class TicketRecord
{
    public long Id { get; set; }
    public string BatchId { get; set; } = "";
    public DateTime SubmittedAtUtc { get; set; }

    public string CardEntered { get; set; } = "";
    public string CardNormalized { get; set; } = "";
    public string AccountEntered { get; set; } = "";
    public string AccountNormalized { get; set; } = "";
    public string TraceEntered { get; set; } = "";
    public string TraceNormalized { get; set; } = "";
    public DateTime TransactionDate { get; set; }

    /// <summary>Submitted amount; null means use the evidence row's amount.</summary>
    public decimal? Amount { get; set; }

    /// <summary>BSS dispute remark recorded from the overlay (Payable / Successful).</summary>
    public string Remarks { get; set; } = "";

    /// <summary>Amount shown in BSS for this dispute, when entered by the operator.</summary>
    public decimal? BssAmount { get; set; }

    /// <summary>Trace shown in BSS for this dispute, when entered by the operator.</summary>
    public string? BssTrace { get; set; }

    /// <summary>Operator has finished comparing this ticket in BSS.</summary>
    public bool BssProcessed { get; set; }

    public DateTime? BssProcessedAtUtc { get; set; }

    /// <summary>Filename of the uploaded BSS overlay screenshot, stored in Data/screenshots.</summary>
    public string? BssScreenshot { get; set; }

    public TicketStatus Status { get; set; }
    public MatchBasis MatchBasis { get; set; }
    public Confidence Confidence { get; set; }
    public string ReviewReason { get; set; } = "";

    // Evidence
    public string? MatchedLine { get; set; }
    public string? HeaderLine { get; set; }
    public string? ContextBefore { get; set; }
    public string? ContextAfter { get; set; }
    public int LineNumber { get; set; }
    public string? SourceArchive { get; set; }
    public string? SourceEntry { get; set; }
    public string? EntryHash { get; set; }
    public DateTime? VerifiedAtUtc { get; set; }
    public string? FailureReason { get; set; }
    public string SearchedScopes { get; set; } = "";
    public bool HasReversal { get; set; }
    public int DailyNumber { get; set; }

    /// <summary>Cardholder name captured from a pasted complaint, when provided.</summary>
    public string AccountName { get; set; } = "";

    /// <summary>Merchant name from a pasted complaint table; written to column B of the sheet.</summary>
    public string MerchantName { get; set; } = "";

    /// <summary>Set once the complaint sheet has accepted this ticket's row.</summary>
    public bool SheetSent { get; set; }

    /// <summary>Row in the complaint workbook where this ticket was written; 0 until sent.</summary>
    public int SheetRow { get; set; }

    /// <summary>Year of the workbook that received the row.</summary>
    public int SheetYear { get; set; }

    /// <summary>Set when an edited ticket still needs its sheet row updated.</summary>
    public bool SheetDirty { get; set; }

    /// <summary>All matched lines; persisted separately, not a column here.</summary>
    public List<TicketEvidence> Evidences { get; set; } = new();
}

/// <summary>One row in the submit dialog.</summary>
public class TicketSubmitItem
{
    public string CardNumber { get; set; } = "";
    public string AccountNo { get; set; } = "";
    public DateTime? Date { get; set; }
    public string TraceNo { get; set; } = "";
    public string AccountName { get; set; } = "";
    public string MerchantName { get; set; } = "";
    public string Amount { get; set; } = "";
    public string? ValidationError { get; set; }

    /// <summary>Dialog-only reference text from a pasted complaint; not persisted.</summary>
    public string ReferenceText { get; set; } = "";
}

/// <summary>A matched transaction line stored as evidence for a ticket.</summary>
public class TicketEvidence
{
    public int LineNumber { get; set; }
    public string MatchedLine { get; set; } = "";
    public string HeaderLine { get; set; } = "";
    public string ContextBefore { get; set; } = "";
    public string ContextAfter { get; set; } = "";
    public string SourceArchive { get; set; } = "";
    public string SourceEntry { get; set; } = "";
    public string EntryHash { get; set; } = "";
    public string Kind { get; set; } = "Verified";
    public string ReviewReason { get; set; } = "";
    public bool IsPrimary { get; set; }

    /// <summary>Came from a report matching NlkFtpSettings.AutoOpenPatterns.</summary>
    public bool IsDefault { get; set; }
}

/// <summary>Result of verifying a single ticket.</summary>
public class TicketVerificationResult
{
    public TicketStatus Status { get; set; }
    public MatchBasis MatchBasis { get; set; }
    public Confidence Confidence { get; set; }
    public string ReviewReason { get; set; } = "";

    public string? MatchedLine { get; set; }
    public string? HeaderLine { get; set; }
    public string? ContextBefore { get; set; }
    public string? ContextAfter { get; set; }
    public int LineNumber { get; set; }
    public string? SourceArchive { get; set; }
    public string? SourceEntry { get; set; }
    public string? EntryHash { get; set; }
    public string SearchedScopes { get; set; } = "";
    public List<TicketEvidence> Evidences { get; set; } = new();

    public static TicketVerificationResult Failed(string reason) => new()
    {
        Status = TicketStatus.Failed,
        ReviewReason = reason
    };
}

/// <summary>Overlay-supplied BSS lookup fields for a ticket with no report match.</summary>
public sealed record BssFieldEdit(string? Date, string? Card, string? Account, string? Trace);

/// <summary>Editable entered fields for an existing ticket.</summary>
public class TicketEdit
{
    public string CardNumber { get; set; } = "";
    public string AccountNo { get; set; } = "";
    public DateTime? TransactionDate { get; set; }
    public string TraceNo { get; set; } = "";
    public string AccountName { get; set; } = "";
    public string MerchantName { get; set; } = "";
    public string Amount { get; set; } = "";
}
