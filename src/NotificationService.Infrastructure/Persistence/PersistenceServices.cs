using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NotificationService.Application.Notifications;

namespace NotificationService.Infrastructure.Persistence;

/// <summary>getNotificationStatistics: one GROUP BY over the tenant's notifications of the period.</summary>
internal sealed class NotificationStatisticsReader(NotificationDbContext db) : INotificationStatisticsReader
{
    public async Task<IReadOnlyList<NotificationCount>> CountAsync(DateTime from, DateTime to, CancellationToken cancellationToken) =>
        await db.Notifications
            .AsNoTracking()
            .Where(n => n.CreatedAt >= from && n.CreatedAt <= to)
            .GroupBy(n => new { n.Status, n.Channel, n.NotificationType })
            .Select(g => new NotificationCount(g.Key.Status, g.Key.Channel, g.Key.NotificationType, g.Count()))
            .ToListAsync(cancellationToken);
}

public static class DatabaseMigrationExtensions
{
    /// <summary>Applies pending EF Core migrations; creates the database on first run.</summary>
    public static async Task MigrateNotificationDatabaseAsync(this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NotificationDbContext>();
        await db.Database.MigrateAsync(cancellationToken);
    }
}
