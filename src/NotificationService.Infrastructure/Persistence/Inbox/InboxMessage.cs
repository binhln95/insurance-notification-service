namespace NotificationService.Infrastructure.Persistence.Inbox;

/// <summary>
/// A consumed event (table <c>notification_event_inbox</c>, business document 5.5), recorded in the same transaction as the
/// notifications it created, so a redelivered message is recognised by its <c>eventId</c> and skipped.
/// </summary>
public sealed class InboxMessage
{
    internal const string EventIdIndex = "ux_notification_event_inbox_event_id";

    public Guid Id { get; init; }

    /// <summary>The producer's <c>eventId</c> (or the provider's id for delivery feedback). Unique.</summary>
    public string EventId { get; init; } = null!;

    public string EventType { get; init; } = null!;

    /// <summary>The producer (envelope <c>source</c>), e.g. payment, policy, claims; <c>ses</c> for delivery feedback.</summary>
    public string Source { get; init; } = null!;

    public Guid? TenantId { get; init; }

    public DateTime ProcessedAt { get; init; }

    /// <summary><c>processed</c>, <c>ignored</c> (not for this service) or <c>rejected</c> (could not apply; see <see cref="Error"/>).</summary>
    public string Status { get; init; } = null!;

    public string? Error { get; init; }
}
