using NotificationService.Domain.Notifications;

namespace NotificationService.Application.Common.Interfaces;

/// <summary>Operational counters (business document goals: delivery history and monitoring).</summary>
public interface INotificationMetrics
{
    /// <summary>A notification was created, with its first status (Pending, Failed, Cancelled).</summary>
    void Created(string notificationType, NotificationChannel channel, NotificationStatus status);

    void Attempted(NotificationChannel channel, string provider, DeliveryAttemptStatus status);
}

/// <summary>Randomness for retry jitter; replaceable in tests.</summary>
public interface IRandomSource
{
    /// <summary>A number in [0, 1).</summary>
    double NextDouble();
}
