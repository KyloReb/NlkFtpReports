using System.Text.Json;
using Microsoft.AspNetCore.Components;
using NlkFtpReports.Models;
using NlkFtpReports.Services;

namespace NlkFtpReports.Components.Pages;

public partial class NewEmailReview
{
    [Inject] private IEmailSubmissionStore Store { get; set; } = null!;
    [Inject] private EmailApprovalService Approval { get; set; } = null!;
    [Inject] private TicketService Tickets { get; set; } = null!;
    [Inject] private SenderRegistry Senders { get; set; } = null!;
    [Inject] private NavigationManager Nav { get; set; } = null!;

    private readonly string[] _tabs = { "AwaitingReview", "Approved", "Rejected", "DeadLetter" };
    private string _tab = "AwaitingReview";
    private List<EmailSubmissionRecord> _items = new();
    private List<EmailDeadLetterRecord> _deadLetters = new();
    private Dictionary<string, int> _counts = new();
    private string? _selectedMessageId;
    private EmailSubmissionRecord? Selected =>
        _items.FirstOrDefault(x => x.MessageId == _selectedMessageId);
    private List<EmailAttachmentRecord> _attachments = new();
    private TicketSubmitItem _form = new();
    private string? _reviewNote;
    private string? _error;
    private string? _notice;
    private bool _busy;
    private bool _registryOpen;
    private List<SenderEntry> _registryEntries = new();
    private string _newSenderEmail = "";
    private string _newSenderMerchant = "";
    private string? _fullImageUrl;

    private int TabCount(string tab) => tab == "DeadLetter"
        ? _deadLetters.Count
        : _counts.GetValueOrDefault(tab, 0);

    private static string TabLabel(string tab) => tab switch
    {
        "AwaitingReview" => "Awaiting review",
        "Approved" => "Approved",
        "Rejected" => "Rejected",
        _ => "Dead letter"
    };

    protected override async Task OnInitializedAsync() => await LoadAsync();

    private async Task LoadAsync()
    {
        _counts = await Store.EmailStatusCountsAsync();
        _deadLetters = await Store.ListEmailDeadLettersAsync();
        _items = _tab == "DeadLetter"
            ? new()
            : await Store.ListEmailSubmissionsAsync(_tab);
        if (_selectedMessageId != null && !_items.Any(x => x.MessageId == _selectedMessageId))
            _selectedMessageId = null;
        if (_selectedMessageId != null)
            await SelectAsync(_selectedMessageId, reload: false);
        if (_registryOpen) _registryEntries = Senders.Load().ToList();
    }

    private async Task SetTabAsync(string tab)
    {
        _tab = tab;
        _selectedMessageId = null;
        _attachments.Clear();
        _error = null;
        _notice = null;
        await LoadAsync();
    }

    private async Task SelectAsync(string messageId, bool reload = true)
    {
        _selectedMessageId = messageId;
        _error = null;
        _notice = null;
        _fullImageUrl = null;
        if (reload) await LoadAsync();
        var submission = await Store.GetEmailSubmissionAsync(messageId);
        if (submission == null) return;
        _attachments = await Store.ListEmailAttachmentsAsync(messageId);
        try
        {
            _form = JsonSerializer.Deserialize<TicketSubmitItem>(submission.DerivedJson ?? "{}") ?? new();
        }
        catch (JsonException)
        {
            _form = new();
        }
        if (string.IsNullOrWhiteSpace(_form.MerchantName))
            _form.MerchantName = submission.MerchantName ?? "";
        _reviewNote = submission.ReviewNote;
        StateHasChanged();
    }

    private async Task ApproveAsync()
    {
        if (Selected == null || _busy) return;
        _busy = true;
        _error = null;
        _notice = null;
        StateHasChanged();
        try
        {
            var result = await Approval.ApproveAsync(Selected.MessageId, _form);
            if (result.Ok)
            {
                _notice = $"Approved — ticket #{result.TicketId} created and verified.";
                await LoadAsync();
            }
            else
            {
                _error = result.Error ?? "Approval failed; the email remains in review.";
            }
        }
        catch (Exception ex)
        {
            _error = $"Approval failed: {ex.Message}";
        }
        finally
        {
            _busy = false;
            StateHasChanged();
        }
    }

    private async Task RejectAsync()
    {
        if (Selected == null || _busy) return;
        _busy = true;
        _error = null;
        _notice = null;
        StateHasChanged();
        try
        {
            var result = await Approval.RejectAsync(Selected.MessageId, _reviewNote);
            if (result.Ok)
            {
                _notice = "Rejected; no ticket was created.";
                await LoadAsync();
            }
            else _error = result.Error;
        }
        finally
        {
            _busy = false;
            StateHasChanged();
        }
    }

    private void ToggleRegistry()
    {
        _registryOpen = !_registryOpen;
        if (_registryOpen) _registryEntries = Senders.Load().ToList();
    }

    private void AddRegistryEntry()
    {
        if (string.IsNullOrWhiteSpace(_newSenderEmail) || string.IsNullOrWhiteSpace(_newSenderMerchant)) return;
        _registryEntries.Add(new SenderEntry(_newSenderEmail.Trim().ToLowerInvariant(), _newSenderMerchant.Trim()));
        _newSenderEmail = "";
        _newSenderMerchant = "";
    }

    private void RemoveRegistryEntry(SenderEntry entry) => _registryEntries.Remove(entry);

    private async Task SaveRegistryAsync()
    {
        _error = null;
        var rows = _registryEntries.Select(e => new
        {
            Email = e.Email,
            Merchant = e.Merchant,
            Enabled = true
        }).ToArray();
        var path = Senders.RegistryPath;
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(rows,
            new JsonSerializerOptions { WriteIndented = true }));
        _registryEntries = Senders.Load().ToList();
        _notice = "Sender registry saved; changes apply on the next poll.";
    }

    private static string AttachmentUrl(string messageId, long id) =>
        $"/api/email-attachments/{Uri.EscapeDataString(messageId)}/{id}";

    private void OpenFullImage(string url) => _fullImageUrl = url;
    private void CloseFullImage() => _fullImageUrl = null;
    private void OpenTicket(long id) => Nav.NavigateTo("/tickets?ticket=" + id);
}
