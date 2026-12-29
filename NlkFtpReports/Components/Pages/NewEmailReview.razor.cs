using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Options;
using NlkFtpReports.Models;
using NlkFtpReports.Services;

namespace NlkFtpReports.Components.Pages;

public partial class NewEmailReview
{
    [Inject] private IEmailSubmissionStore Store { get; set; } = null!;
    [Inject] private EmailInboxPreviewService Preview { get; set; } = null!;
    [Inject] private IEmailClientFactory ClientFactory { get; set; } = null!;
    [Inject] private IAttachmentStore AttachmentStore { get; set; } = null!;
    [Inject] private IOptions<EmailInboxOptions> InboxOptions { get; set; } = null!;
    [Inject] private EmailApprovalService Approval { get; set; } = null!;
    [Inject] private TicketService Tickets { get; set; } = null!;
    [Inject] private SenderRegistry Senders { get; set; } = null!;
    [Inject] private NavigationManager Nav { get; set; } = null!;

    private readonly string[] _tabs = { "Inbox", "AwaitingReview", "Approved", "Rejected", "DeadLetter" };
    private string _tab = "Inbox";
    private List<EmailInboxPreviewItem> _inboxItems = new();
    private EmailInboxPreviewItem? _selectedInbox;
    private string? _inboxBody;
    private string? _inboxWarning;
    private string? _inboxError;
    private bool _inboxBusy;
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

    private int TabCount(string tab) => tab switch
    {
        "Inbox" => _inboxItems.Count,
        "DeadLetter" => _deadLetters.Count,
        _ => _counts.GetValueOrDefault(tab, 0)
    };

    private static string TabLabel(string tab) => tab switch
    {
        "Inbox" => "Gmail inbox",
        "AwaitingReview" => "Awaiting review",
        "Approved" => "Approved",
        "Rejected" => "Rejected",
        _ => "Dead letter"
    };

    protected override async Task OnInitializedAsync() => await LoadAsync();

    private async Task LoadAsync()
    {
        if (_tab == "Inbox")
        {
            try
            {
                _inboxItems = (await Preview.GetRecentAsync(50)).ToList();
                _inboxError = null;
            }
            catch (Exception ex)
            {
                _inboxError = $"Cannot open Gmail inbox: {ex.Message}";
            }
            return;
        }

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
        _selectedInbox = null;
        _inboxBody = null;
        _inboxWarning = null;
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

    private async Task SelectInboxAsync(EmailInboxPreviewItem item)
    {
        if (_inboxBusy) return;
        _selectedInbox = item;
        _inboxBody = null;
        _inboxWarning = null;
        _inboxError = null;
        _attachments.Clear();
        _inboxBusy = true;
        StateHasChanged();
        try
        {
            await using var client = await ClientFactory.OpenAsync(InboxOptions.Value);
            var message = await client.GetMessageAsync(item.Uid);
            if (message == null)
            {
                _inboxError = "This message is no longer in the mailbox.";
                return;
            }
            _inboxBody = EmailContentNormalizer.Normalize(
                message.BodyText, message.BodyHtml, InboxOptions.Value.MaxBodyChars);
            var messageId = string.IsNullOrWhiteSpace(message.MessageId)
                ? "inbox-" + item.Uid
                : message.MessageId;
            var saved = await AttachmentStore.SaveAsync(messageId, message.Attachments);
            foreach (var a in saved.Saved)
            {
                await Store.InsertEmailAttachmentAsync(new EmailAttachmentRecord
                {
                    MessageId = messageId,
                    FileName = a.FileName,
                    ContentType = a.ContentType,
                    Bytes = a.Bytes,
                    StoredPath = a.StoredPath,
                    Sha256 = a.Sha256,
                    IsImage = a.IsImage
                });
            }
            _attachments = await Store.ListEmailAttachmentsAsync(messageId);
            _inboxWarning = string.Join(" ", new[] { parsedWarning(message, saved.Saved.Count) }
                .Concat(saved.Warnings).Where(w => !string.IsNullOrWhiteSpace(w)));
        }
        catch (Exception ex)
        {
            _inboxError = $"Cannot load message: {ex.Message}";
        }
        finally
        {
            _inboxBusy = false;
            StateHasChanged();
        }

        string? parsedWarning(EmailMessageEnvelope envelope, int images)
        {
            var parsed = EmailComplaintParser.Parse(envelope.BodyText, envelope.BodyHtml,
                Senders, envelope.Sender, InboxOptions.Value.SenderMerchantConflictPolicy,
                InboxOptions.Value.MaxBodyChars, images);
            return parsed.ParseWarning;
        }
    }

    private async Task CaptureInboxAsync(EmailInboxPreviewItem item)
    {
        if (_inboxBusy || !item.IsAllowlisted) return;
        _inboxBusy = true;
        _inboxError = null;
        StateHasChanged();
        try
        {
            await using var client = await ClientFactory.OpenAsync(InboxOptions.Value);
            var message = await client.GetMessageAsync(item.Uid);
            if (message == null) { _inboxError = "Message no longer in mailbox."; return; }
            var messageId = string.IsNullOrWhiteSpace(message.MessageId)
                ? "inbox-" + item.Uid : message.MessageId;
            if (await Store.HasEmailSubmissionAsync(messageId))
            {
                _notice = "Already in the review queue.";
                await SetTabAsync("AwaitingReview");
                await SelectAsync(messageId);
                return;
            }
            var saved = await AttachmentStore.SaveAsync(messageId, message.Attachments);
            var body = EmailContentNormalizer.Normalize(
                message.BodyText, message.BodyHtml, InboxOptions.Value.MaxBodyChars);
            var parsed = EmailComplaintParser.Parse(message.BodyText, message.BodyHtml,
                Senders, message.Sender, InboxOptions.Value.SenderMerchantConflictPolicy,
                InboxOptions.Value.MaxBodyChars, saved.Saved.Count);
            var now = DateTime.UtcNow;
            var submission = new EmailSubmissionRecord
            {
                MessageId = messageId,
                Sender = item.Sender,
                Subject = item.Subject,
                ReceivedUtc = item.ReceivedUtc,
                BodyText = body,
                BodyHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                    System.Text.Encoding.UTF8.GetBytes(body))),
                Status = "AwaitingReview",
                MerchantName = parsed.Item.MerchantName,
                DerivedJson = JsonSerializer.Serialize(parsed.Item),
                ParseWarning = string.Join(" ", new[] { parsed.ParseWarning }
                    .Concat(saved.Warnings).Where(w => !string.IsNullOrWhiteSpace(w))),
                CreatedUtc = now,
                UpdatedUtc = now
            };
            var rows = saved.Saved.Select(a => new EmailAttachmentRecord
            {
                MessageId = messageId, FileName = a.FileName, ContentType = a.ContentType,
                Bytes = a.Bytes, StoredPath = a.StoredPath, Sha256 = a.Sha256, IsImage = a.IsImage
            }).ToList();
            await Store.SaveEmailSubmissionWithAttachmentsAsync(submission, rows);
            _notice = "Captured for review. No ticket created until you approve.";
            await SetTabAsync("AwaitingReview");
            await SelectAsync(messageId);
        }
        catch (Exception ex)
        {
            _inboxError = $"Capture failed: {ex.Message}";
        }
        finally
        {
            _inboxBusy = false;
            StateHasChanged();
        }
    }

    private void AddSenderFromInbox(string sender)
    {
        _registryOpen = true;
        _newSenderEmail = sender;
        _newSenderMerchant = "";
        _registryEntries = Senders.Load().ToList();
        StateHasChanged();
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
