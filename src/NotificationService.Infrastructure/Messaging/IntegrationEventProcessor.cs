using System.Text.Json;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using NotificationService.Application.Common.Exceptions;
using NotificationService.Application.Common.Interfaces;
using NotificationService.Application.Notifications;
using NotificationService.Domain.Common;
using NotificationService.Infrastructure.Persistence;
using NotificationService.Infrastructure.Persistence.Inbox;

namespace NotificationService.Infrastructure.Messaging;

public enum ProcessingOutcome
{
    /// <summary>Applied: notifications created, or delivery feedback recorded.</summary>
    Processed,

    /// <summary>Not for this service (no mapping, unknown message id) or nothing to change.</summary>
    Ignored,

    /// <summary>Seen before (same eventId): skipped.</summary>
    Duplicate,

    /// <summary>Could not be applied for a business reason (no tenant, untrusted source). Retrying would not help.</summary>
    Rejected,
}

/// <summary>
/// Applies one message from the inbox queue exactly once per id (business document 6.4: idempotent consumers, no exactly-once
/// assumption). For an event, the notifications and the <c>notification_event_inbox</c> row are saved in one transaction, in
/// the event's tenant scope and with its correlation id. Short by design: it only creates notifications; the delivery worker
/// sends them.
/// </summary>
public sealed class IntegrationEventProcessor(IServiceScopeFactory scopeFactory, NotificationMetrics metrics, ILogger<IntegrationEventProcessor> logger)
{
    /// <exception cref="JsonException">The body is neither an event envelope nor an SES record (ends in the dead-letter queue).</exception>
    public async Task<ProcessingOutcome> ProcessAsync(string body, CancellationToken cancellationToken)
    {
        var message = IncomingMessage.Parse(body);
        var (type, outcome) = message switch
        {
            IncomingEvent e => (e.EventType, await ProcessEventAsync(e, cancellationToken)),
            SesFeedback f => ($"ses.{f.Kind}", await ProcessFeedbackAsync(f, cancellationToken)),
            _ => throw new JsonException("Unsupported message."),
        };
        metrics.Consumed(type, outcome.ToString().ToLowerInvariant());
        return outcome;
    }

    private async Task<ProcessingOutcome> ProcessEventAsync(IncomingEvent incoming, CancellationToken cancellationToken)
    {
        var key = incoming.EventId.ToString();
        await using var scope = scopeFactory.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<NotificationDbContext>();

        if (await db.InboxMessages.AnyAsync(m => m.EventId == key, cancellationToken))
        {
            logger.LogInformation("Event {EventType} {EventId} already processed; skipped.", incoming.EventType, incoming.EventId);
            return ProcessingOutcome.Duplicate;
        }

        if (incoming.TenantId is { } tenantId)
        {
            services.GetRequiredService<ITenantScope>().Use(tenantId);
        }

        services.GetRequiredService<ICorrelationContext>().Set(incoming.CorrelationId ?? key);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        EventHandlingResult result;
        try
        {
            result = await services.GetRequiredService<ISender>().Send(new HandleNotificationEventCommand(incoming.ToNotificationEvent()), cancellationToken);
        }
        catch (Exception ex) when (ex is DomainException or NotFoundException or ForbiddenException or ValidationException)
        {
            await transaction.RollbackAsync(cancellationToken);
            logger.LogWarning(ex, "Event {EventType} {EventId} rejected: {Reason}", incoming.EventType, incoming.EventId, ex.Message);
            return await RecordAsync(Record(key, incoming.EventType, incoming.Source, incoming.TenantId, ProcessingOutcome.Rejected, ex.Message), cancellationToken);
        }

        var outcome = result.Mapped ? ProcessingOutcome.Processed : ProcessingOutcome.Ignored;
        db.InboxMessages.Add(Record(key, incoming.EventType, incoming.Source, incoming.TenantId, outcome, null));
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (IsInboxDuplicate(ex))
        {
            return ProcessingOutcome.Duplicate; // another consumer won the race for the same event
        }

        logger.LogInformation("Event {EventType} {EventId} from {Source}: {Outcome}, {Created} notification(s).",
            incoming.EventType, incoming.EventId, incoming.Source, outcome, result.Created);
        return outcome;
    }

    private async Task<ProcessingOutcome> ProcessFeedbackAsync(SesFeedback feedback, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<NotificationDbContext>();

        if (await db.InboxMessages.AnyAsync(m => m.EventId == feedback.InboxKey, cancellationToken))
        {
            return ProcessingOutcome.Duplicate;
        }

        // SES knows nothing of tenants: find the notification across all of them by the id SES gave its message.
        var target = await db.Notifications.IgnoreQueryFilters().AsNoTracking()
            .Where(n => n.ProviderMessageId == feedback.MessageId)
            .Select(n => new { n.Id, n.TenantId })
            .FirstOrDefaultAsync(cancellationToken);

        var outcome = ProcessingOutcome.Ignored;
        if (target is not null && feedback.Feedback is { } kind)
        {
            services.GetRequiredService<ITenantScope>().Use(target.TenantId);
            var changed = await services.GetRequiredService<ISender>().Send(
                new ApplyDeliveryFeedbackCommand(target.Id, kind, feedback.At, feedback.Code, feedback.Detail), cancellationToken);
            outcome = changed ? ProcessingOutcome.Processed : ProcessingOutcome.Ignored;
        }

        logger.LogInformation("SES {Kind} for message {MessageId} (notification {NotificationId}): {Outcome}.",
            feedback.Kind, feedback.MessageId, target?.Id, outcome);
        return await RecordAsync(Record(feedback.InboxKey, $"ses.{feedback.Kind}", "ses", target?.TenantId, outcome, null), cancellationToken);
    }

    private async Task<ProcessingOutcome> RecordAsync(InboxMessage record, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NotificationDbContext>();
        db.InboxMessages.Add(record);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (IsInboxDuplicate(ex))
        {
            return ProcessingOutcome.Duplicate;
        }

        return Enum.Parse<ProcessingOutcome>(record.Status, ignoreCase: true);
    }

    private static InboxMessage Record(string eventId, string eventType, string? source, Guid? tenantId, ProcessingOutcome outcome, string? error) =>
        new()
        {
            Id = Uuid7.NewGuid(),
            EventId = eventId.Length > 200 ? eventId[..200] : eventId,
            EventType = eventType.Length > 200 ? eventType[..200] : eventType,
            Source = source is { Length: > 100 } s ? s[..100] : source ?? "unknown",
            TenantId = tenantId,
            ProcessedAt = DateTime.UtcNow,
            Status = outcome.ToString().ToLowerInvariant(),
            Error = error is { Length: > 2000 } ? error[..2000] : error,
        };

    private static bool IsInboxDuplicate(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: InboxMessage.EventIdIndex };
}
