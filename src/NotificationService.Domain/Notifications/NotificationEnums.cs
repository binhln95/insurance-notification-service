namespace NotificationService.Domain.Notifications;

/// <summary>Communication medium (business document 3.3).</summary>
public enum NotificationChannel
{
    Email,
    Sms,
    Push,
}

/// <summary>
/// Lifecycle of a notification (business document 4.1). <see cref="Sent"/> means the provider accepted the request, not that
/// the recipient received it: <see cref="Delivered"/> needs the provider's delivery feedback.
/// </summary>
public enum NotificationStatus
{
    /// <summary>Created; waiting for its first attempt, or for a scheduled retry (<c>NextAttemptAt</c>).</summary>
    Pending,

    /// <summary>A delivery worker holds it until <c>NextAttemptAt</c> (its lease).</summary>
    Processing,

    Sent,
    Delivered,

    /// <summary>Permanently failed: a permanent error, or every retry used up.</summary>
    Failed,

    /// <summary>Cancelled before delivery, by an operator or because the recipient opted out.</summary>
    Cancelled,
}

/// <summary>
/// Transactional messages are needed for the contract or the operation (payment confirmation, claim status). Marketing messages
/// are promotional and need the recipient's explicit consent (business document 3.6).
/// </summary>
public enum NotificationCategory
{
    Transactional,
    Marketing,
}

/// <summary>Result of one delivery attempt (business document 3.5).</summary>
public enum DeliveryAttemptStatus
{
    /// <summary>The provider accepted the message (the notification becomes Sent).</summary>
    Accepted,

    /// <summary>The provider confirmed delivery to the recipient.</summary>
    Delivered,

    /// <summary>Timeout, outage, throttling: retried according to the retry policy.</summary>
    TransientFailure,

    /// <summary>Invalid address, rejected content, bounce: never retried automatically.</summary>
    PermanentFailure,
}
