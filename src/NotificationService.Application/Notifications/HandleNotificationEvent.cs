using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NotificationService.Application.Common.Interfaces;
using NotificationService.Application.Common.Messaging;
using NotificationService.Domain.Common;
using NotificationService.Domain.Notifications;

namespace NotificationService.Application.Notifications;

/// <summary>
/// A business event received from another service (business document 6.2), flattened: <see cref="Data"/> holds the envelope's
/// <c>data</c> fields by name (nested fields as <c>a.b</c>, lists comma-separated), ready to fill templates.
/// </summary>
public sealed record NotificationEvent(
    Guid EventId,
    string EventType,
    string? Source,
    Guid? TenantId,
    DateTime OccurredAt,
    string? CorrelationId,
    IReadOnlyDictionary<string, string?> Data);

/// <summary>Creates the notifications an event calls for (event mappings in configuration). Never sends them itself.</summary>
public sealed record HandleNotificationEventCommand(NotificationEvent Event) : ICommand<EventHandlingResult>;

/// <param name="Created">Notifications created (any status).</param>
/// <param name="AlreadyCreated">Mappings skipped because this event already created their notification.</param>
public sealed record EventHandlingResult(bool Mapped, int Created, int AlreadyCreated);

internal sealed class HandleNotificationEventHandler(
    NotificationComposer composer,
    IRepository<Notification, Guid> notifications,
    IUnitOfWork unitOfWork,
    INotificationMetrics metrics,
    IOptions<NotificationOptions> options,
    ILogger<HandleNotificationEventHandler> logger)
    : ICommandHandler<HandleNotificationEventCommand, EventHandlingResult>
{
    public async Task<EventHandlingResult> Handle(HandleNotificationEventCommand request, CancellationToken cancellationToken)
    {
        var e = request.Event;
        if (!options.Value.EventMappings.TryGetValue(e.EventType, out var mappings) || mappings.Count == 0)
        {
            return new EventHandlingResult(false, 0, 0);
        }

        if (e.TenantId is not { } tenantId)
        {
            throw new DomainException("event.invalid", $"{e.EventType} {e.EventId} has no tenantId.");
        }

        var created = new List<Notification>();
        var skipped = 0;
        foreach (var mapping in mappings)
        {
            if (mapping.Sources.Length > 0 && !mapping.Sources.Contains(e.Source ?? string.Empty, StringComparer.OrdinalIgnoreCase))
            {
                throw new DomainException("event.untrusted_source",
                    $"{e.EventType} must come from {string.Join(" or ", mapping.Sources)}, not {e.Source ?? "an unknown source"}.");
            }

            var sourceEventId = e.EventId.ToString();
            if (await notifications.AnyAsync(new NotificationFromSourceSpec(sourceEventId, mapping.NotificationType, mapping.Channel), cancellationToken))
            {
                skipped++;
                continue;
            }

            var notification = await composer.ComposeAsync(new CompositionRequest(
                tenantId,
                mapping.NotificationType,
                mapping.TemplateCodeOrType,
                mapping.Channel,
                RecipientId: Field(e, mapping.RecipientIdField) is { } rid && Guid.TryParse(rid, out var id) ? id : null,
                Address: mapping.AddressField is null ? null : Field(e, mapping.AddressField),
                Language: Field(e, "language"),
                Variables: Variables(e),
                SourceEventId: sourceEventId,
                SourceEventType: e.EventType,
                Priority: mapping.Priority,
                CorrelationId: e.CorrelationId ?? sourceEventId,
                RequestedBy: null), cancellationToken);

            notifications.Add(notification);
            created.Add(notification);
        }

        // A concurrent consumer handling the same event loses on the unique (source, type, channel) index: a conflict.
        await unitOfWork.SaveChangesAsync(cancellationToken);

        foreach (var notification in created)
        {
            metrics.Created(notification.NotificationType, notification.Channel, notification.Status);
            logger.LogInformation("{EventType} {EventId} → {NotificationType} on {Channel}: {Status} ({NotificationId})",
                e.EventType, e.EventId, notification.NotificationType, notification.Channel, notification.Status, notification.Id);
        }

        return new EventHandlingResult(true, created.Count, skipped);
    }

    private static string? Field(NotificationEvent e, string name) =>
        e.Data.TryGetValue(name, out var value) && !string.IsNullOrWhiteSpace(value) ? value : null;

    /// <summary>The event's data plus EventType and OccurredAt, available to every template.</summary>
    private static Dictionary<string, string?> Variables(NotificationEvent e)
    {
        var variables = new Dictionary<string, string?>(e.Data, StringComparer.OrdinalIgnoreCase);
        variables.TryAdd("EventType", e.EventType);
        variables.TryAdd("OccurredAt", e.OccurredAt.ToString("yyyy-MM-dd HH:mm 'UTC'"));
        return variables;
    }
}
