using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using NlkFtpReports.Models;
using NlkFtpReports.Services;

namespace NlkFtpReports.Components;

public partial class TicketSubmitDialog
{
    [Inject] private TicketService Tickets { get; set; } = null!;

    [Parameter] public EventCallback OnClose { get; set; }
    [Parameter] public EventCallback<string> OnToast { get; set; }
    [Parameter] public EventCallback OnSubmitted { get; set; }

    private readonly List<TicketSubmitItem> _rows = new() { new TicketSubmitItem() };
    private List<TicketRecord> _results = new();
    private bool _busy;
    private bool _submitted;
    private string? _error;

    private bool _pasteMode;
    private string _pasteText = "";
    private string? _parseMessage;
    private string? _parseError;

    private void SetPasteMode(bool enabled)
    {
        _pasteMode = enabled;
        _error = null;
    }

    private void ParsePastedText()
    {
        _parseError = null;
        _parseMessage = null;

        if (string.IsNullOrWhiteSpace(_pasteText))
        {
            _parseError = "Paste complaint text first.";
            return;
        }

        var results = TicketTextParser.ParseAll(_pasteText);
        var parsed = results.Where(r => r.Item != null).Select(r => r.Item!).ToList();
        if (parsed.Count == 0)
        {
            _parseError = results.FirstOrDefault()?.Error ?? "No ticket could be parsed.";
            return;
        }

        _rows.Clear();
        _rows.AddRange(parsed);
        _submitted = false;
        _results.Clear();

        var skipped = results.Count - parsed.Count;
        _parseMessage = $"{parsed.Count} ticket(s) ready" +
            (skipped > 0 ? $"; {skipped} block(s) skipped" : "") +
            ". Review the fields below.";
        StateHasChanged();
    }

    private string SubmitLabel => _busy
        ? "Searching archives..."
        : $"Submit {_rows.Count} ticket{(_rows.Count == 1 ? "" : "s")}";

    private void AddRow()
    {
        _rows.Add(new TicketSubmitItem());
        _error = null;
    }

    private void RemoveRow(int index)
    {
        if (index >= 0 && index < _rows.Count && _rows.Count > 1)
        {
            _rows.RemoveAt(index);
            _error = null;
        }
    }

    private async Task OnKeyDown(KeyboardEventArgs e)
    {
        if (e.Key == "Escape") await Cancel();
    }

    private async Task Cancel() => await OnClose.InvokeAsync();

    private async Task SubmitAsync()
    {
        if (_busy) return;

        _error = null;
        var error = _rows.Select((row, i) =>
            {
                var msg = TicketValidator.Validate(row);
                return msg == null ? null : $"Ticket #{i + 1}: {msg}";
            })
            .FirstOrDefault(m => m != null);

        if (error != null)
        {
            _error = error;
            return;
        }

        _busy = true;
        StateHasChanged();
        try
        {
            _results = await Tickets.QueueAsync(_rows);
            _submitted = true;
            var queued = _results.Count(r => r.Status == TicketStatus.Pending);
            await OnSubmitted.InvokeAsync();
            await OnToast.InvokeAsync(
                $"{queued} ticket(s) queued — verification runs when you open Processed Tickets.");
        }
        catch (Exception ex)
        {
            _error = $"Submission failed: {ex.Message}";
        }
        finally
        {
            _busy = false;
            StateHasChanged();
        }
    }
}
