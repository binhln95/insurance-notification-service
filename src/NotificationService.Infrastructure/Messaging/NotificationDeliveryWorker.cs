using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NotificationService.Application.Common.Interfaces;
using NotificationService.Application.Notifications;
using NotificationService.Infrastructure.Persistence;

namespace NotificationService.Infrastructure.Messaging;

/// <summary>
/// Sends due notifications in the background (business document 6.4: keep event handlers short). Each round it takes a batch
/// of due notifications, most urgent first, with <c>FOR UPDATE SKIP LOCKED</c> so several instances never take the same one,
/// marks them Processing under a lease, then delivers them in parallel, each in its tenant's scope.
/// </summary>
/// <remarks>
/// Retries need no separate scheduler: a transient failure puts the notification back to Pending with its next attempt time,
/// and a later round picks it up. A crash leaves it Processing until the lease ends, after which it is taken again.
/// </remarks>
internal sealed class NotificationDeliveryWorker(
    IServiceScopeFactory scopeFactory,
    IOptions<MessagingOptions> options,
    ILogger<NotificationDeliveryWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value.Delivery;
        if (!settings.Enabled)
        {
            logger.LogInformation("Delivery worker disabled (Messaging:Delivery:Enabled = false).");
            return;
        }

        logger.LogInformation("Delivery worker started: batches of {BatchSize}, {Parallelism} at a time.", settings.BatchSize, settings.MaxParallelism);
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(Math.Max(1, settings.PollIntervalSeconds)));
        try
        {
            do
            {
                try
                {
                    // Keep going while full batches come back; otherwise wait for the next tick.
                    while (await RunOnceAsync(stoppingToken) >= settings.BatchSize)
                    {
                    }
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    logger.LogWarning(ex, "Delivery round failed; retrying in {Interval}s.", settings.PollIntervalSeconds);
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down. Notifications taken but not sent are picked up again when their lease ends.
        }
    }

    /// <returns>How many notifications were taken.</returns>
    internal async Task<int> RunOnceAsync(CancellationToken cancellationToken)
    {
        var settings = options.Value.Delivery;
        var taken = await TakeDueAsync(settings, cancellationToken);
        await Parallel.ForEachAsync(
            taken,
            new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, settings.MaxParallelism), CancellationToken = cancellationToken },
            async (item, ct) => await DeliverAsync(item, ct));
        return taken.Count;
    }

    private async Task<List<TakenNotification>> TakeDueAsync(DeliveryWorkerOptions settings, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NotificationDbContext>();
        var now = scope.ServiceProvider.GetRequiredService<IDateTimeProvider>().UtcNow;

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var ids = await db.Database
            .SqlQuery<Guid>($"""
                SELECT id AS "Value" FROM notification.notifications
                WHERE status IN ('pending', 'processing') AND next_attempt_at <= {now}
                ORDER BY priority, next_attempt_at
                LIMIT {settings.BatchSize}
                FOR UPDATE SKIP LOCKED
                """)
            .ToListAsync(cancellationToken);
        if (ids.Count == 0)
        {
            return [];
        }

        var notifications = await db.Notifications.IgnoreQueryFilters().Where(n => ids.Contains(n.Id)).ToListAsync(cancellationToken);
        var leaseUntil = now.AddSeconds(Math.Max(10, settings.LeaseSeconds));
        foreach (var notification in notifications)
        {
            notification.StartProcessing(now, leaseUntil);
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return notifications.Select(n => new TakenNotification(n.Id, n.TenantId, n.CorrelationId)).ToList();
    }

    private async Task DeliverAsync(TakenNotification item, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var services = scope.ServiceProvider;
        services.GetRequiredService<ITenantScope>().Use(item.TenantId);
        services.GetRequiredService<ICorrelationContext>().Set(item.CorrelationId ?? item.Id.ToString());

        using (logger.BeginScope(new Dictionary<string, object> { ["NotificationId"] = item.Id, ["CorrelationId"] = item.CorrelationId ?? string.Empty }))
        {
            try
            {
                await services.GetRequiredService<ISender>().Send(new DeliverNotificationCommand(item.Id), cancellationToken);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                // Left Processing: taken again when its lease ends.
                logger.LogError(ex, "Delivering notification {NotificationId} failed; it is retried after its lease.", item.Id);
            }
        }
    }

    private sealed record TakenNotification(Guid Id, Guid TenantId, string? CorrelationId);
}
