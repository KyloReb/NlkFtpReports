namespace NlkFtpReports.Models;

public enum TicketStatus
{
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
}

/// <summary>One row in the submit dialog.</summary>
public class TicketSubmitItem
{
    public string CardNumber { get; set; } = "";
    public string AccountNo { get; set; } = "";
    public DateTime? Date { get; set; }
    public string TraceNo { get; set; } = "";
    public string? ValidationError { get; set; }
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

    public static TicketVerificationResult Failed(string reason) => new()
    {
        Status = TicketStatus.Failed,
        ReviewReason = reason
    };
}
