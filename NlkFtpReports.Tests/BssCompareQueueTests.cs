using NlkFtpReports.Models;
using NlkFtpReports.Services;

namespace NlkFtpReports.Tests;

public class BssCompareQueueTests
{
    private static List<TicketRecord> Sample() => new()
    {
        new() { Id = 1, TransactionDate = new DateTime(2026, 12, 20) },
        new() { Id = 2, TransactionDate = new DateTime(2026, 12, 22) },
        new() { Id = 3, TransactionDate = new DateTime(2026, 12, 22), BssProcessed = true },
        new() { Id = 4, TransactionDate = new DateTime(2026, 12, 21) }
    };

    [Fact]
    public void RemainingExcludesProcessedAndOrdersByTransactionDateDescThenIdDesc()
    {
        var remaining = BssCompareQueue.Remaining(Sample());
        Assert.Equal(new[] { 2L, 4L, 1L }, remaining.Select(t => t.Id));
    }

    [Fact]
    public void StepForwardSkipsProcessedTickets()
    {
        var remaining = BssCompareQueue.Remaining(Sample());
        Assert.Equal(4L, BssCompareQueue.Step(remaining, 2, 1)?.Id);
        Assert.Equal(1L, BssCompareQueue.Step(remaining, 4, 1)?.Id);
        Assert.Equal(1L, BssCompareQueue.Step(remaining, 1, 1)?.Id);
    }

    [Fact]
    public void StepBackwardSkipsProcessedTickets()
    {
        var remaining = BssCompareQueue.Remaining(Sample());
        Assert.Equal(2L, BssCompareQueue.Step(remaining, 4, -1)?.Id);
        Assert.Equal(4L, BssCompareQueue.Step(remaining, 1, -1)?.Id);
        Assert.Equal(2L, BssCompareQueue.Step(remaining, 2, -1)?.Id);
    }

    [Fact]
    public void StepFromProcessedTicketStartsAtFirstRemaining()
    {
        var remaining = BssCompareQueue.Remaining(Sample());
        Assert.Equal(2L, BssCompareQueue.Step(remaining, 3, 1)?.Id);
        Assert.Equal(2L, BssCompareQueue.Step(remaining, 3, -1)?.Id);
    }

    [Fact]
    public void StepReturnsNullWhenAllTicketsAreProcessed()
    {
        var tickets = Sample();
        foreach (var ticket in tickets) ticket.BssProcessed = true;
        var remaining = BssCompareQueue.Remaining(tickets);
        Assert.Empty(remaining);
        Assert.Null(BssCompareQueue.Step(remaining, 2, 1));
        Assert.Equal(0, BssCompareQueue.Position(remaining, 2));
    }

    [Fact]
    public void NotFoundTicketsAreSkippedUnlessShowNotFoundIsOn()
    {
        var tickets = Sample();
        tickets.Add(new() { Id = 5, TransactionDate = new DateTime(2026, 12, 23), Status = TicketStatus.NotFound });

        var hidden = BssCompareQueue.Remaining(tickets);
        Assert.Equal(new[] { 2L, 4L, 1L }, hidden.Select(t => t.Id));
        Assert.Equal(2L, BssCompareQueue.Step(hidden, 5, 1)?.Id);

        var shown = BssCompareQueue.Remaining(tickets, showNotFound: true);
        Assert.Equal(new[] { 5L, 2L, 4L, 1L }, shown.Select(t => t.Id));
        Assert.Equal(2L, BssCompareQueue.Step(shown, 5, 1)?.Id);
    }

    [Fact]
    public void ShowNotFoundChangedRaisesEvent()
    {
        var seen = new List<bool>();
        Action<bool> handler = seen.Add;
        BssCompareState.ShowNotFoundChanged += handler;
        try
        {
            var state = new BssCompareState();
            Assert.False(state.ShowNotFound);
            state.SetShowNotFound(true);
            Assert.True(state.ShowNotFound);
            state.SetShowNotFound(false);
            Assert.Equal(new[] { true, false }, seen);
        }
        finally
        {
            BssCompareState.ShowNotFoundChanged -= handler;
            new BssCompareState().SetShowNotFound(false);
        }
    }

    [Fact]
    public void PositionCountsOnlyRemainingTickets()
    {
        var remaining = BssCompareQueue.Remaining(Sample());
        Assert.Equal(1, BssCompareQueue.Position(remaining, 2));
        Assert.Equal(2, BssCompareQueue.Position(remaining, 4));
        Assert.Equal(3, BssCompareQueue.Position(remaining, 1));
        Assert.Equal(0, BssCompareQueue.Position(remaining, 3));
    }
}
