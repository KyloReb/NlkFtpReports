using Microsoft.AspNetCore.Components;
using NlkFtpReports.Models;
using NlkFtpReports.Services;

namespace NlkFtpReports.Components.Pages;

public partial class Compare
{
    [Inject] private TicketService TicketSvc { get; set; } = null!;
    [Inject] private BssCompareState CompareState { get; set; } = null!;
    [SupplyParameterFromQuery(Name = "ticket")] private long TicketId { get; set; }

    private List<TicketRecord> _tickets = new();
    private TicketRecord? _ticket;
    private TransactionRow? _matchedRow;
    private int _index = -1;
    private bool _loading = true;

    private bool HasPrev => _index > 0;
    private bool HasNext => _index >= 0 && _index < _tickets.Count - 1;

    protected override async Task OnInitializedAsync()
    {
        _tickets = (await TicketSvc.ListAsync())
            .OrderByDescending(t => t.TransactionDate)
            .ThenByDescending(t => t.Id)
            .ToList();
        await SelectByIdAsync(TicketId);
    }

    protected override async Task OnParametersSetAsync()
    {
        if (_tickets.Count > 0 && TicketId != (_ticket?.Id ?? 0))
            await SelectByIdAsync(TicketId);
    }

    private async Task SelectByIdAsync(long id)
    {
        _index = _tickets.FindIndex(t => t.Id == id);
        if (_index < 0) _index = 0;
        _ticket = _tickets.Count > 0 ? _tickets[_index] : null;
        _matchedRow = null;

        if (_ticket != null)
        {
            var evidences = await TicketSvc.GetEvidencesAsync(_ticket.Id);
            var line = TicketEvidencePresenter.PrimaryLine(evidences) ?? _ticket.MatchedLine;
            if (!string.IsNullOrWhiteSpace(line) &&
                TransactionRowParser.TryParse(line, out var parsed))
            {
                _matchedRow = parsed;
            }
        }

        CompareState.Set(_ticket, _matchedRow);
        _loading = false;
    }

    private Task PrevAsync() => SelectIndexAsync(_index - 1);
    private Task NextAsync() => SelectIndexAsync(_index + 1);

    private async Task SelectIndexAsync(int index)
    {
        if (index < 0 || index >= _tickets.Count) return;
        TicketId = _tickets[index].Id;
        await SelectByIdAsync(TicketId);
    }
}
