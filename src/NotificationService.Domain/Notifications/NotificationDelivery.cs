using NotificationService.Domain.Common;

namespace NotificationService.Domain.Notifications;

/// <summary>
/// One attempt to hand a notification to a provider (business document 3.5). Created only by <see cref="Notification"/>;
/// immutable once recorded, except for the delivery confirmation the provider may send later.
/// </summary>
public sealed class NotificationDelivery : Entity<Guid>
{
    public const int ErrorMessageMaxLength = 2000;

    private NotificationDelivery()
    {
    }

    internal NotificationDelivery(
        Guid notificationId, string provider, int attemptNumber, DeliveryOutcome outcome, DateTime attemptedAt, DateTime completedAt)
        : base(Uuid7.NewGuid())
    {
        NotificationId = notificationId;
        Provider = provider;
        AttemptNumber = attemptNumber;
        Status = outcome.Status;
        ProviderMessageId = outcome.ProviderMessageId;
        ErrorCode = outcome.ErrorCode;
        ErrorMessage = Truncate(outcome.ErrorMessage);
        AttemptedAt = attemptedAt;
        CompletedAt = completedAt;
    }

    public Guid NotificationId { get; private set; }

    /// <summary>Provider name, e.g. <c>ses</c>, <c>sns-sms</c>, <c>development</c>.</summary>
    public string Provider { get; private set; } = null!;

    /// <summary>The provider's id for the message (SES MessageId), used to match its delivery feedback.</summary>
    public string? ProviderMessageId { get; private set; }

    /// <summary>1 for the first attempt, counting every attempt of the notification, manual retries included.</summary>
    public int AttemptNumber { get; private set; }

    public DeliveryAttemptStatus Status { get; private set; }

    public string? ErrorCode { get; private set; }

    public string? ErrorMessage { get; private set; }

    public DateTime AttemptedAt { get; private set; }

    /// <summary>When the provider answered, or later when it confirmed delivery or reported a bounce.</summary>
    public DateTime? CompletedAt { get; private set; }

    internal void Confirm(DeliveryAttemptStatus status, DateTime at, string? errorCode, string? errorMessage)
    {
        Status = status;
        CompletedAt = at;
        ErrorCode = errorCode ?? ErrorCode;
        ErrorMessage = Truncate(errorMessage) ?? ErrorMessage;
    }

    internal static string? Truncate(string? value) =>
        value is { Length: > ErrorMessageMaxLength } ? value[..ErrorMessageMaxLength] : value;
}

/// <summary>What a provider answered for one attempt.</summary>
public sealed record DeliveryOutcome(DeliveryAttemptStatus Status, string? ProviderMessageId = null, string? ErrorCode = null, string? ErrorMessage = null)
{
    public static DeliveryOutcome Accepted(string? providerMessageId) => new(DeliveryAttemptStatus.Accepted, providerMessageId);

    /// <summary>Accepted and known to be delivered at once (development provider).</summary>
    public static DeliveryOutcome Delivered(string? providerMessageId) => new(DeliveryAttemptStatus.Delivered, providerMessageId);

    public static DeliveryOutcome Transient(string code, string message) => new(DeliveryAttemptStatus.TransientFailure, null, code, message);

    public static DeliveryOutcome Permanent(string code, string message) => new(DeliveryAttemptStatus.PermanentFailure, null, code, message);
}

/// <summary>Delivery feedback a provider sends after accepting a message (SES delivery, bounce and complaint events).</summary>
public enum DeliveryFeedback
{
    Delivered,

    /// <summary>The address does not accept mail: a permanent failure.</summary>
    Bounced,

    /// <summary>The recipient marked the message as spam. Recorded; the notification stays delivered.</summary>
    Complained,
}
