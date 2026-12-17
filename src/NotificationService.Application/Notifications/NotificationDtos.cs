using NotificationService.Domain.Notifications;

namespace NotificationService.Application.Notifications;

public sealed record NotificationDto(
    Guid Id,
    Guid TenantId,
    string NotificationType,
    NotificationCategory Category,
    NotificationChannel Channel,
    Guid? RecipientId,
    string? RecipientAddress,
    Guid? TemplateId,
    int? TemplateVersion,
    string? Language,
    string? Subject,
    string? Content,
    NotificationStatus Status,
    int Priority,
    string? CorrelationId,
    string SourceEventId,
    string? SourceEventType,
    Guid? RequestedBy,
    DateTime CreatedAt,
    DateTime? SentAt,
    DateTime? DeliveredAt,
    DateTime? NextAttemptAt,
    int AttemptCount,
    string? FailureCode,
    string? FailureReason,
    IReadOnlyList<NotificationDeliveryDto> Deliveries)
{
    public static NotificationDto From(Notification n) =>
        new(n.Id, n.TenantId, n.NotificationType, n.Category, n.Channel, n.RecipientId, n.RecipientAddress, n.TemplateId,
            n.TemplateVersion, n.Language, n.Subject, n.Content, n.Status, n.Priority, n.CorrelationId, n.SourceEventId,
            n.SourceEventType, n.RequestedBy, n.CreatedAt, n.SentAt, n.DeliveredAt, n.NextAttemptAt, n.Deliveries.Count,
            n.FailureCode, n.FailureReason,
            n.Deliveries.OrderBy(d => d.AttemptNumber).Select(NotificationDeliveryDto.From).ToList());
}

public sealed record NotificationDeliveryDto(
    Guid Id,
    Guid NotificationId,
    string Provider,
    string? ProviderMessageId,
    int AttemptNumber,
    DeliveryAttemptStatus Status,
    string? ErrorCode,
    string? ErrorMessage,
    DateTime AttemptedAt,
    DateTime? CompletedAt)
{
    public static NotificationDeliveryDto From(NotificationDelivery d) =>
        new(d.Id, d.NotificationId, d.Provider, d.ProviderMessageId, d.AttemptNumber, d.Status, d.ErrorCode, d.ErrorMessage,
            d.AttemptedAt, d.CompletedAt);
}

/// <summary>Counts over a period (business document 8.1 getNotificationStatistics).</summary>
public sealed record NotificationStatisticsDto(
    DateTime From,
    DateTime To,
    int Total,
    IReadOnlyList<NotificationStatusCountDto> ByStatus,
    IReadOnlyList<NotificationChannelCountDto> ByChannel,
    IReadOnlyList<NotificationTypeCountDto> ByType)
{
    /// <summary>Sent + Delivered over everything that finished (Sent, Delivered, Failed); null when nothing finished.</summary>
    public double? SuccessRate { get; init; }
}

public sealed record NotificationStatusCountDto(NotificationStatus Status, int Count);

public sealed record NotificationChannelCountDto(NotificationChannel Channel, int Count, int Failed);

public sealed record NotificationTypeCountDto(string NotificationType, int Count, int Failed);
