using NotificationService.Domain.Notifications;

namespace NotificationService.Application.Common.Interfaces;

/// <summary>
/// Delivers messages on one channel through one vendor (business document 7.1, Strategy pattern). Implementations live in
/// Infrastructure, next to the vendor SDK: Amazon SES for email, Amazon SNS for SMS, and a development provider.
/// </summary>
public interface INotificationProvider
{
    NotificationChannel Channel { get; }

    /// <summary>Recorded on each delivery attempt, e.g. <c>ses</c>.</summary>
    string Name { get; }

    /// <summary>
    /// Hands one message to the vendor. Classifies the result instead of throwing: transient failures (timeouts, throttling,
    /// outages) are retried, permanent ones (invalid address, rejected content) are not.
    /// </summary>
    Task<DeliveryOutcome> SendAsync(NotificationMessage message, CancellationToken cancellationToken);
}

/// <summary>Picks the provider of a channel (business document 7.2).</summary>
public interface INotificationProviderFactory
{
    /// <returns><c>null</c> when no provider is configured for the channel.</returns>
    INotificationProvider? For(NotificationChannel channel);
}

/// <summary>What a provider sends: the rendered message and where to.</summary>
/// <param name="Subject">Email subject or push title; <c>null</c> for SMS.</param>
/// <param name="Body">HTML for email, plain text otherwise.</param>
public sealed record NotificationMessage(
    Guid NotificationId,
    Guid TenantId,
    string NotificationType,
    NotificationChannel Channel,
    string RecipientAddress,
    string? Subject,
    string Body,
    string? CorrelationId);
