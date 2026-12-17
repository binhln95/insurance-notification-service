using NotificationService.Domain.Common;

namespace NotificationService.Domain.Notifications;

/// <summary>
/// A message the platform intends to deliver to one recipient on one channel (business document 3.1, Notification aggregate
/// 9.2). It owns its delivery attempts and its lifecycle (4.2):
/// <code>
/// Pending ──► Processing ──► Sent ──► Delivered
///    ▲            │  │         └────► Failed (bounce)
///    └─ retry ────┘  └──────────────► Failed (permanent error, or no retry left) ──► Pending (manual retry)
/// Pending ──► Cancelled
/// </code>
/// The content is rendered once, when the notification is created, so every attempt sends exactly the same message and the
/// template version used is recorded.
/// </summary>
public sealed class Notification : AggregateRoot<Guid>
{
    public const int SubjectMaxLength = 500;
    public const int ContentMaxLength = 100_000;
    public const int FailureReasonMaxLength = 2000;

    /// <summary>The recipient's address could not be found (no address in the event, none in the recipient directory).</summary>
    public const string RecipientUnresolvedCode = "recipient.unresolved";

    /// <summary>The recipient turned this notification type off on this channel, or never consented to marketing.</summary>
    public const string OptedOutCode = "recipient.opted_out";

    public const string RetriesExhaustedCode = "delivery.retries_exhausted";

    private readonly List<NotificationDelivery> _deliveries = [];

    private Notification()
    {
    }

    private Notification(NotificationDraft draft, DateTime now) : base(Uuid7.NewGuid())
    {
        Guard.Utc(now, nameof(now));
        Guard.NotEmpty(draft.TenantId, "notification.tenant_required", "Tenant");

        TenantId = draft.TenantId;
        NotificationType = Guard.Identifier(draft.NotificationType, "notification.type_invalid", "Notification type");
        Category = draft.Category;
        Channel = draft.Channel;
        RecipientId = draft.RecipientId;
        RecipientAddress = string.IsNullOrWhiteSpace(draft.RecipientAddress)
            ? null
            : Notifications.RecipientAddress.Normalize(draft.Channel, draft.RecipientAddress);
        TemplateId = draft.TemplateId;
        TemplateVersion = draft.TemplateVersion;
        Language = draft.Language;
        Subject = draft.Subject is { Length: > SubjectMaxLength } s ? s[..SubjectMaxLength] : draft.Subject;
        Content = draft.Content is { Length: > ContentMaxLength }
            ? throw new DomainException("notification.content_too_long", $"Rendered content exceeds {ContentMaxLength} characters.")
            : draft.Content;
        Priority = Math.Clamp(draft.Priority, 1, 9);
        CorrelationId = draft.CorrelationId is { Length: > 100 } c ? c[..100] : draft.CorrelationId;
        SourceEventId = Guard.NotEmpty(draft.SourceEventId, "notification.source_required", "Source event id", 200);
        SourceEventType = draft.SourceEventType;
        RequestedBy = draft.RequestedBy;
        CreatedAt = now;
    }

    public Guid TenantId { get; private set; }

    /// <summary>Stable business purpose, e.g. <c>PaymentConfirmation</c> (business document 3.2).</summary>
    public string NotificationType { get; private set; } = null!;

    public NotificationCategory Category { get; private set; }

    public NotificationChannel Channel { get; private set; }

    /// <summary>The customer or user the message is for, when known.</summary>
    public Guid? RecipientId { get; private set; }

    /// <summary>Email, E.164 phone number or push token; <c>null</c> only for a notification that failed to resolve it.</summary>
    public string? RecipientAddress { get; private set; }

    public Guid? TemplateId { get; private set; }

    public int? TemplateVersion { get; private set; }

    public string? Language { get; private set; }

    public string? Subject { get; private set; }

    /// <summary>The rendered message; <c>null</c> only for a notification that failed before rendering.</summary>
    public string? Content { get; private set; }

    public NotificationStatus Status { get; private set; } = NotificationStatus.Pending;

    /// <summary>1 (most urgent) to 9. Due notifications are sent in this order.</summary>
    public int Priority { get; private set; }

    public string? CorrelationId { get; private set; }

    /// <summary>
    /// The event that caused it (<c>eventId</c>), or <c>manual:&lt;idempotency key&gt;</c> for sendNotification. Unique with
    /// <see cref="NotificationType"/> and <see cref="Channel"/>: a redelivered event never notifies twice.
    /// </summary>
    public string SourceEventId { get; private set; } = null!;

    public string? SourceEventType { get; private set; }

    /// <summary>Who submitted it manually (sendNotification); <c>null</c> for event-driven notifications.</summary>
    public Guid? RequestedBy { get; private set; }

    public DateTime CreatedAt { get; private set; }

    public DateTime? SentAt { get; private set; }

    public DateTime? DeliveredAt { get; private set; }

    /// <summary>Pending: when it is due. Processing: when the worker's lease ends. Otherwise <c>null</c>.</summary>
    public DateTime? NextAttemptAt { get; private set; }

    /// <summary>Attempts since creation or since the last manual retry; the retry policy counts these.</summary>
    public int RoundAttempts { get; private set; }

    /// <summary>The provider id of the accepted attempt, used to match delivery feedback.</summary>
    public string? ProviderMessageId { get; private set; }

    public string? FailureCode { get; private set; }

    public string? FailureReason { get; private set; }

    public IReadOnlyList<NotificationDelivery> Deliveries => _deliveries.AsReadOnly();

    /// <summary>A notification ready to send, due at once.</summary>
    public static Notification Create(NotificationDraft draft, DateTime now)
    {
        if (string.IsNullOrWhiteSpace(draft.RecipientAddress))
        {
            throw new DomainException(RecipientUnresolvedCode, "A notification to send needs a recipient address.");
        }

        if (string.IsNullOrEmpty(draft.Content))
        {
            throw new DomainException("notification.content_required", "A notification to send needs content.");
        }

        return new Notification(draft, now) { NextAttemptAt = now };
    }

    /// <summary>
    /// A notification that cannot be sent (unknown recipient, missing template, render error). Kept as Failed so operations see
    /// what was not delivered and why; an invalid address is not stored.
    /// </summary>
    public static Notification CreateFailed(NotificationDraft draft, string failureCode, string reason, DateTime now)
    {
        var safe = draft with
        {
            RecipientAddress = RecipientAddressOrNull(draft),
        };
        var notification = new Notification(safe, now) { Status = NotificationStatus.Failed };
        notification.SetFailure(failureCode, reason);
        return notification;
    }

    /// <summary>Not sent because the recipient opted out (or never consented to marketing).</summary>
    public static Notification CreateSuppressed(NotificationDraft draft, string reason, DateTime now)
    {
        var notification = new Notification(draft with { RecipientAddress = RecipientAddressOrNull(draft) }, now)
        {
            Status = NotificationStatus.Cancelled,
        };
        notification.SetFailure(OptedOutCode, reason);
        return notification;
    }

    public bool IsDue(DateTime now) =>
        Status is NotificationStatus.Pending or NotificationStatus.Processing && NextAttemptAt is { } due && due <= now;

    /// <summary>
    /// A delivery worker takes the notification until <paramref name="leaseUntil"/>. A notification still Processing after its
    /// lease ended was abandoned by a crashed worker and may be taken again (at-least-once delivery).
    /// </summary>
    public void StartProcessing(DateTime now, DateTime leaseUntil)
    {
        if (!IsDue(now))
        {
            throw new DomainException("notification.not_due", $"Notification {Id} is {Status} and not due.");
        }

        Status = NotificationStatus.Processing;
        NextAttemptAt = leaseUntil;
    }

    /// <summary>
    /// Records the provider's answer to one attempt and moves the notification on: Sent, Pending again with a retry scheduled
    /// (transient failure), or Failed (permanent failure, or no retry left).
    /// </summary>
    /// <param name="random">In [0, 1), spreads the retry delay (see <see cref="RetryPolicy.DelayBefore"/>).</param>
    public void RecordAttempt(
        string provider, DeliveryOutcome outcome, DateTime attemptedAt, DateTime completedAt, RetryPolicy retryPolicy, double random)
    {
        if (Status != NotificationStatus.Processing)
        {
            throw new DomainException("notification.invalid_transition", $"Cannot record an attempt on a {Status} notification.");
        }

        RoundAttempts++;
        _deliveries.Add(new NotificationDelivery(Id, provider, _deliveries.Count + 1, outcome, attemptedAt, completedAt));

        switch (outcome.Status)
        {
            case DeliveryAttemptStatus.Accepted or DeliveryAttemptStatus.Delivered:
                Status = outcome.Status == DeliveryAttemptStatus.Delivered ? NotificationStatus.Delivered : NotificationStatus.Sent;
                SentAt = completedAt;
                DeliveredAt = outcome.Status == DeliveryAttemptStatus.Delivered ? completedAt : null;
                ProviderMessageId = outcome.ProviderMessageId;
                NextAttemptAt = null;
                FailureCode = null;
                FailureReason = null;
                break;

            case DeliveryAttemptStatus.PermanentFailure:
                Fail(outcome.ErrorCode ?? "delivery.permanent_failure", outcome.ErrorMessage ?? "The provider rejected the message.");
                break;

            case DeliveryAttemptStatus.TransientFailure:
                var code = outcome.ErrorCode ?? "delivery.transient_failure";
                var message = outcome.ErrorMessage ?? "The provider could not take the message.";
                if (retryPolicy.DelayBefore(RoundAttempts + 1, random) is { } delay)
                {
                    Status = NotificationStatus.Pending;
                    NextAttemptAt = completedAt + delay;
                    SetFailure(code, message);
                }
                else
                {
                    Fail(RetriesExhaustedCode, $"Gave up after {RoundAttempts} attempt(s). Last error {code}: {message}");
                }

                break;
        }
    }

    /// <summary>Applies the provider's later feedback for the accepted attempt. Returns false when it changes nothing.</summary>
    public bool ApplyFeedback(DeliveryFeedback feedback, DateTime at, string? detailCode = null, string? detail = null)
    {
        var attempt = _deliveries.LastOrDefault(d => d.ProviderMessageId is not null && d.ProviderMessageId == ProviderMessageId);

        switch (feedback)
        {
            case DeliveryFeedback.Delivered when Status == NotificationStatus.Sent:
                Status = NotificationStatus.Delivered;
                DeliveredAt = at;
                attempt?.Confirm(DeliveryAttemptStatus.Delivered, at, null, null);
                return true;

            case DeliveryFeedback.Bounced when Status is NotificationStatus.Sent or NotificationStatus.Delivered:
                var code = detailCode ?? "delivery.bounced";
                attempt?.Confirm(DeliveryAttemptStatus.PermanentFailure, at, code, detail);
                Fail(code, detail ?? "The recipient's provider refused the message.");
                return true;

            case DeliveryFeedback.Complained when Status is NotificationStatus.Sent or NotificationStatus.Delivered:
                // The message reached the recipient; the complaint is kept for operations, the status stays.
                SetFailure(detailCode ?? "delivery.complaint", detail ?? "The recipient reported the message as spam.");
                return true;

            default:
                return false;
        }
    }

    /// <summary>An operator stops a notification that has not been taken for delivery yet.</summary>
    public void Cancel(string reason, DateTime now)
    {
        if (Status != NotificationStatus.Pending)
        {
            throw new DomainException("notification.not_cancellable", $"Only a pending notification can be cancelled; this one is {Status}.");
        }

        Status = NotificationStatus.Cancelled;
        NextAttemptAt = null;
        SetFailure("notification.cancelled", Guard.NotEmpty(reason, "notification.reason_required", "Reason", FailureReasonMaxLength));
    }

    /// <summary>
    /// Retries a Failed notification (retryNotification): a new round of attempts under the retry policy. A notification that never
    /// had a usable address can be retried with <paramref name="recipientAddress"/>, e.g. once the recipient registered one.
    /// </summary>
    public void Retry(DateTime now, string? recipientAddress = null)
    {
        if (Status != NotificationStatus.Failed)
        {
            throw new DomainException("notification.not_retryable", $"Only a failed notification can be retried; this one is {Status}.");
        }

        if (string.IsNullOrEmpty(Content))
        {
            throw new DomainException("notification.not_retryable",
                $"The notification has no rendered content ({FailureCode}); fix the template and send a new one.");
        }

        if (!string.IsNullOrWhiteSpace(recipientAddress))
        {
            RecipientAddress = Notifications.RecipientAddress.Normalize(Channel, recipientAddress);
        }

        if (RecipientAddress is null)
        {
            throw new DomainException(RecipientUnresolvedCode, "The notification has no recipient address to retry with.");
        }

        Status = NotificationStatus.Pending;
        NextAttemptAt = now;
        RoundAttempts = 0;
        FailureCode = null;
        FailureReason = null;
    }

    private void Fail(string code, string reason)
    {
        Status = NotificationStatus.Failed;
        NextAttemptAt = null;
        SetFailure(code, reason);
    }

    private void SetFailure(string code, string reason)
    {
        FailureCode = code.Length > 100 ? code[..100] : code;
        FailureReason = reason.Length > FailureReasonMaxLength ? reason[..FailureReasonMaxLength] : reason;
    }

    private static string? RecipientAddressOrNull(NotificationDraft draft) =>
        Notifications.RecipientAddress.IsValid(draft.Channel, draft.RecipientAddress) ? draft.RecipientAddress : null;
}

/// <summary>Everything a new notification is made of; the rendered subject and content included.</summary>
public sealed record NotificationDraft(
    Guid TenantId,
    string NotificationType,
    NotificationCategory Category,
    NotificationChannel Channel,
    Guid? RecipientId,
    string? RecipientAddress,
    string SourceEventId,
    string? SourceEventType = null,
    Guid? TemplateId = null,
    int? TemplateVersion = null,
    string? Language = null,
    string? Subject = null,
    string? Content = null,
    int Priority = 5,
    string? CorrelationId = null,
    Guid? RequestedBy = null);
