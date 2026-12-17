using System.Diagnostics.Metrics;
using NotificationService.Application.Common.Interfaces;
using NotificationService.Domain.Notifications;

namespace NotificationService.Infrastructure;

/// <summary>
/// Metrics on the .NET meter <c>NotificationService</c>, exported over OpenTelemetry when an OTLP endpoint is configured
/// (otherwise visible with <c>dotnet-counters monitor --counters NotificationService</c>). Queue depth and message age are
/// SQS's own CloudWatch metrics, alarmed on by the infrastructure.
/// </summary>
public sealed class NotificationMetrics : INotificationMetrics
{
    public const string MeterName = "NotificationService";

    private readonly Counter<long> _created;
    private readonly Counter<long> _attempts;
    private readonly Counter<long> _consumed;

    public NotificationMetrics(IMeterFactory factory)
    {
        var meter = factory.Create(MeterName);
        _created = meter.CreateCounter<long>("notifications.created", description: "Notifications created, by type, channel and first status.");
        _attempts = meter.CreateCounter<long>("notifications.delivery_attempts", description: "Delivery attempts, by channel, provider and outcome.");
        _consumed = meter.CreateCounter<long>("notifications.events_consumed", description: "Consumed events, by type and outcome.");
    }

    public void Created(string notificationType, NotificationChannel channel, NotificationStatus status) =>
        _created.Add(1, new("type", notificationType), new("channel", channel.ToString()), new("status", status.ToString()));

    public void Attempted(NotificationChannel channel, string provider, DeliveryAttemptStatus status) =>
        _attempts.Add(1, new("channel", channel.ToString()), new("provider", provider), new("outcome", status.ToString()));

    public void Consumed(string eventType, string outcome) => _consumed.Add(1, new("type", eventType), new("outcome", outcome));
}
