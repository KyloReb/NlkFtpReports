using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NlkFtpReports.Models;
using NlkFtpReports.Services;

namespace NlkFtpReports.Tests;

public class BssClassifyTests
{
    private static (TicketDb Db, TicketService Svc, BssCompareState State) Create()
    {
        var path = Path.Combine(Path.GetTempPath(), "nlk-classify-" + Guid.NewGuid().ToString("N") + ".db");
        var db = new TicketDb(Options.Create(new NlkFtpSettings { TicketDbPath = path }));
        var state = new BssCompareState();
        var svc = new TicketService(db, null!, NullLogger<TicketService>.Instance,
            Options.Create(new NlkFtpSettings()), null!, null!, null!, state);
        return (db, svc, state);
    }

    private static void Cleanup(TicketDb db)
    {
        var path = db.DatabasePath;
        db.Dispose();
        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            var file = path + suffix;
            if (File.Exists(file)) File.Delete(file);
        }
    }

    private static TicketRecord NewNotFound(bool sheetSent = false) => new()
    {
        BatchId = "batch",
        SubmittedAtUtc = DateTime.UtcNow,
        Status = TicketStatus.NotFound,
        TransactionDate = new DateTime(2026, 12, 16),
        SheetSent = sheetSent,
        SheetRow = sheetSent ? 300 : 0,
        SheetYear = 2026
    };

    [Fact]
    public async Task NotFoundPayablePersistsEditedFieldsAndAmount()
    {
        var (db, svc, state) = Create();
        try
        {
            var id = await db.InsertAsync(NewNotFound(sheetSent: true));

            var result = await svc.ClassifyBssAsync(id, "Payable", 9210m, "120488",
                new BssFieldEdit("12/16/2026", "4162960188571872", "109651139417", "018940"));

            Assert.True(result.Ok);
            var loaded = (await db.GetAsync(id))!;
            Assert.Equal("Payable", loaded.Remarks);
            Assert.Equal("4162960188571872", loaded.CardEntered);
            Assert.Equal("109651139417", loaded.AccountEntered);
            Assert.Equal("018940", loaded.TraceEntered);
            Assert.Equal(9210m, loaded.Amount);
            Assert.Equal(9210m, loaded.BssAmount);
            Assert.Equal("120488", loaded.BssTrace);
            Assert.True(loaded.SheetDirty);
            Assert.Equal("9210.00", state.Current?.Amount);
            Assert.Equal("4162960188571872", state.Current?.Card);
        }
        finally { Cleanup(db); }
    }

    [Fact]
    public async Task ClassificationPreservesProcessedAndSheetFlags()
    {
        var (db, svc, _) = Create();
        try
        {
            var ticket = NewNotFound(sheetSent: true);
            ticket.BssProcessed = true;
            ticket.BssProcessedAtUtc = DateTime.UtcNow;
            ticket.MerchantName = "Cavite APC Lending Company Inc.";
            var id = await db.InsertAsync(ticket);

            var result = await svc.ClassifyBssAsync(id, "Payable", 9210m, null,
                new BssFieldEdit("12/16/2026", "4162960188571872", "109651139417", "018940"));

            Assert.True(result.Ok);
            var loaded = (await db.GetAsync(id))!;
            Assert.True(loaded.BssProcessed);
            Assert.Equal(ticket.BssProcessedAtUtc!.Value.ToUniversalTime(),
                loaded.BssProcessedAtUtc!.Value.ToUniversalTime());
            Assert.True(loaded.SheetSent);
            Assert.Equal(300, loaded.SheetRow);
            Assert.Equal(2026, loaded.SheetYear);
            Assert.True(loaded.SheetDirty);
            Assert.Equal("Cavite APC Lending Company Inc.", loaded.MerchantName);
        }
        finally { Cleanup(db); }
    }

    [Fact]
    public async Task VerifiedTicketIgnoresOverlayFieldEdits()
    {
        var (db, svc, _) = Create();
        try
        {
            var ticket = NewNotFound();
            ticket.Status = TicketStatus.Verified;
            ticket.CardEntered = "4162960188571872";
            var id = await db.InsertAsync(ticket);
            await db.ReplaceEvidencesAsync(id, new[]
            {
                new TicketEvidence
                {
                    IsPrimary = true,
                    MatchedLine = "            12/9/2026 12:11:20    573119  018940  018940    BAL   " +
                                  "109651139417      4162960188571872             0.00           0.00"
                }
            });

            var result = await svc.ClassifyBssAsync(id, "Payable", 9210m, null,
                new BssFieldEdit("12/20/2026", "9999999999999999", "", ""));

            Assert.True(result.Ok);
            var loaded = (await db.GetAsync(id))!;
            Assert.Equal("4162960188571872", loaded.CardEntered);
            Assert.Equal(new DateTime(2026, 12, 16), loaded.TransactionDate);
            Assert.Equal(9210m, loaded.Amount);
        }
        finally { Cleanup(db); }
    }

    [Fact]
    public async Task InvalidOverlayDateLeavesTransactionDateUnchanged()
    {
        var (db, svc, _) = Create();
        try
        {
            var id = await db.InsertAsync(NewNotFound());

            var result = await svc.ClassifyBssAsync(id, "Payable", 9210m, null,
                new BssFieldEdit("not-a-date", "4162960188571872", "", ""));

            Assert.True(result.Ok);
            var loaded = (await db.GetAsync(id))!;
            Assert.Equal(new DateTime(2026, 12, 16), loaded.TransactionDate);
            Assert.Equal("4162960188571872", loaded.CardEntered);
        }
        finally { Cleanup(db); }
    }

    [Fact]
    public async Task NotFoundPayableFallsBackToBssTraceAndTrimsFields()
    {
        var (db, svc, state) = Create();
        try
        {
            var id = await db.InsertAsync(NewNotFound());

            var result = await svc.ClassifyBssAsync(id, "Payable", 8820m, "  044981  ",
                new BssFieldEdit("  12/22/2026  ", "  5049049100874378  ", "  0000243410037334  ", "   "));

            Assert.True(result.Ok);
            var loaded = (await db.GetAsync(id))!;
            Assert.Equal("044981", loaded.TraceEntered);
            Assert.Equal("044981", loaded.TraceNormalized);
            Assert.Equal("5049049100874378", loaded.CardEntered);
            Assert.Equal("0000243410037334", loaded.AccountEntered);
            Assert.Equal("044981", state.Current?.Trace);
        }
        finally { Cleanup(db); }
    }

    [Fact]
    public async Task QueueTrimsEnteredIdentifiers()
    {
        var (db, svc, _) = Create();
        try
        {
            var queued = await svc.QueueAsync(new[]
            {
                new TicketSubmitItem
                {
                    CardNumber = "  4895041003556614  ",
                    AccountNo = "  0000243410037334  ",
                    TraceNo = "  074469  ",
                    Date = new DateTime(2026, 12, 22)
                }
            });

            var loaded = (await db.GetAsync(queued[0].Id))!;
            Assert.Equal("4895041003556614", loaded.CardEntered);
            Assert.Equal("0000243410037334", loaded.AccountEntered);
            Assert.Equal("074469", loaded.TraceEntered);
        }
        finally { Cleanup(db); }
    }

    [Fact]
    public async Task NotFoundReversalSetsRemarksAndHasReversalWithFields()
    {
        var (db, svc, state) = Create();
        try
        {
            var ticket = NewNotFound(sheetSent: true);
            ticket.Amount = 8400m;
            var id = await db.InsertAsync(ticket);

            var result = await svc.ClassifyBssAsync(id, "Reversal", null, "  074469  ",
                new BssFieldEdit("12/04/2026", "  4748442240092927  ", "  2245006104  ", "  "));

            Assert.True(result.Ok);
            Assert.Equal("REVERSAL", result.Remarks);
            var loaded = (await db.GetAsync(id))!;
            Assert.Equal("REVERSAL", loaded.Remarks);
            Assert.True(loaded.HasReversal);
            Assert.Equal("074469", loaded.TraceEntered);
            Assert.Equal("074469", loaded.TraceNormalized);
            Assert.Equal("4748442240092927", loaded.CardEntered);
            Assert.Equal(8400m, loaded.Amount);
            Assert.True(loaded.SheetDirty);
            Assert.True(state.Current?.HasReversal);
            Assert.Equal("074469", state.Current?.Trace);
        }
        finally { Cleanup(db); }
    }

    [Fact]
    public async Task VerifiedBssTraceAndAmountOverrideInternalReportValues()
    {
        var (db, svc, state) = Create();
        try
        {
            var ticket = NewNotFound(sheetSent: true);
            ticket.Status = TicketStatus.Verified;
            ticket.TraceEntered = "111111";
            ticket.TraceNormalized = "111111";
            ticket.Amount = 5000m;
            var id = await db.InsertAsync(ticket);

            var result = await svc.ClassifyBssAsync(id, "Reversal", 11325m, "021193", null);

            Assert.True(result.Ok);
            var loaded = (await db.GetAsync(id))!;
            Assert.Equal("021193", loaded.TraceEntered);
            Assert.Equal("021193", loaded.TraceNormalized);
            Assert.Equal("021193", loaded.BssTrace);
            Assert.Equal(11325m, loaded.Amount);
            Assert.Equal(11325m, loaded.BssAmount);
            Assert.True(loaded.SheetDirty);
            Assert.Equal("021193", state.Current?.Trace);
        }
        finally { Cleanup(db); }
    }

    [Fact]
    public async Task BlankBssFieldsLeaveInternalAndSavedBssValuesUntouched()
    {
        var (db, svc, _) = Create();
        try
        {
            var ticket = NewNotFound(sheetSent: true);
            ticket.Status = TicketStatus.Verified;
            ticket.TraceEntered = "111111";
            ticket.TraceNormalized = "111111";
            ticket.Amount = 5000m;
            ticket.BssTrace = "021193";
            ticket.BssAmount = 11325m;
            var id = await db.InsertAsync(ticket);

            var result = await svc.ClassifyBssAsync(id, "Reversal", null, "", null);

            Assert.True(result.Ok);
            var loaded = (await db.GetAsync(id))!;
            Assert.Equal("111111", loaded.TraceEntered);
            Assert.Equal("111111", loaded.TraceNormalized);
            Assert.Equal(5000m, loaded.Amount);
            Assert.Equal("021193", loaded.BssTrace);
            Assert.Equal(11325m, loaded.BssAmount);
        }
        finally { Cleanup(db); }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-100)]
    public async Task ReversalWithNonPositiveBssAmountKeepsTicketAmount(decimal amount)
    {
        var (db, svc, _) = Create();
        try
        {
            var ticket = NewNotFound(sheetSent: true);
            ticket.Status = TicketStatus.Verified;
            ticket.Amount = 5000m;
            var id = await db.InsertAsync(ticket);

            var result = await svc.ClassifyBssAsync(id, "Reversal", amount, null);

            Assert.True(result.Ok);
            var loaded = (await db.GetAsync(id))!;
            Assert.Equal(5000m, loaded.Amount);
            Assert.Null(loaded.BssAmount);
        }
        finally { Cleanup(db); }
    }

    [Fact]
    public async Task NonDigitBssTraceKeepsSavedTrace()
    {
        var (db, svc, _) = Create();
        try
        {
            var ticket = NewNotFound(sheetSent: true);
            ticket.Status = TicketStatus.Verified;
            ticket.TraceEntered = "111111";
            ticket.TraceNormalized = "111111";
            var id = await db.InsertAsync(ticket);

            var result = await svc.ClassifyBssAsync(id, "Reversal", null, "N/A");

            Assert.True(result.Ok);
            var loaded = (await db.GetAsync(id))!;
            Assert.Equal("111111", loaded.TraceEntered);
            Assert.Equal("111111", loaded.TraceNormalized);
            Assert.Null(loaded.BssTrace);
        }
        finally { Cleanup(db); }
    }

    [Fact]
    public async Task ClassifyPreservesMatchedEvidenceFieldsInCompareSnapshot()
    {
        var (db, svc, state) = Create();
        try
        {
            var ticket = NewNotFound();
            ticket.Status = TicketStatus.Verified;
            ticket.CardEntered = "4162960188571872";
            var id = await db.InsertAsync(ticket);
            await db.ReplaceEvidencesAsync(id, new[]
            {
                new TicketEvidence
                {
                    IsPrimary = true,
                    MatchedLine = "            12/9/2026 12:11:20    573119  018940  018940    BAL   " +
                                  "109651139417      4162960188571872             0.00           0.00"
                }
            });
            var line = TicketEvidencePresenter.PrimaryLine(await svc.GetEvidencesAsync(id))!;
            Assert.True(TransactionRowParser.TryParse(line, out var row));
            state.Set((await db.GetAsync(id))!, row);

            var result = await svc.ClassifyBssAsync(id, "Payable", 9210m, null);

            Assert.True(result.Ok);
            Assert.Equal("109651139417", state.Current?.Account);
            Assert.Equal("018940", state.Current?.Trace);
        }
        finally { Cleanup(db); }
    }

    [Fact]
    public async Task ClassifyForOtherTicketDoesNotReplaceCompareSnapshot()
    {
        var (db, svc, state) = Create();
        try
        {
            var a = NewNotFound();
            a.Status = TicketStatus.Verified;
            var idA = await db.InsertAsync(a);
            var idB = await db.InsertAsync(NewNotFound());
            state.Set((await db.GetAsync(idA))!, null);

            var result = await svc.ClassifyBssAsync(idB, "Payable", 9210m, null);

            Assert.True(result.Ok);
            Assert.Equal(idA, state.Current?.TicketId);
        }
        finally { Cleanup(db); }
    }

    [Fact]
    public async Task SwitchingFromReversalToPayableClearsHasReversal()
    {
        var (db, svc, _) = Create();
        try
        {
            var ticket = NewNotFound();
            ticket.HasReversal = true;
            var id = await db.InsertAsync(ticket);

            var result = await svc.ClassifyBssAsync(id, "Payable", 5000m, null, null);

            Assert.True(result.Ok);
            var loaded = (await db.GetAsync(id))!;
            Assert.False(loaded.HasReversal);
            Assert.Equal("Payable", loaded.Remarks);
        }
        finally { Cleanup(db); }
    }

    [Fact]
    public async Task NotFoundPayableWithoutBssAmountAndSuccessfulWithoutDatrAreRejected()
    {
        var (db, svc, _) = Create();
        try
        {
            var id = await db.InsertAsync(NewNotFound());
            var edits = new BssFieldEdit("12/16/2026", "4162960188571872", "", "");

            Assert.False((await svc.ClassifyBssAsync(id, "Payable", null, null, edits)).Ok);
            Assert.False((await svc.ClassifyBssAsync(id, "Successful", 9210m, "018940", edits)).Ok);
            var loaded = (await db.GetAsync(id))!;
            Assert.Equal("", loaded.Remarks);
            Assert.Equal("", loaded.CardEntered);
            Assert.Null(loaded.Amount);
        }
        finally { Cleanup(db); }
    }
}
