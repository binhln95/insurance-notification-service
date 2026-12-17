using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NotificationService.Application.Common.Interfaces;
using NotificationService.Domain.Templates;

namespace NotificationService.Infrastructure.Persistence.Seed;

/// <summary>
/// Brings the platform default templates in line with <see cref="DefaultTemplates"/> at startup: a missing one is created as
/// version 1, a changed one gets a new active version (the old version stays, so past notifications remain traceable).
/// Safe to run from several instances: a concurrent insert loses on the unique version index and is ignored.
/// </summary>
public static class DefaultTemplateSeeder
{
    public static async Task SeedDefaultTemplatesAsync(this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NotificationDbContext>();
        var now = scope.ServiceProvider.GetRequiredService<IDateTimeProvider>().UtcNow;
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(DefaultTemplateSeeder));

        var existing = await db.Templates.IgnoreQueryFilters().Where(t => t.TenantId == null).ToListAsync(cancellationToken);
        var changed = 0;
        foreach (var definition in DefaultTemplates.All)
        {
            var family = existing
                .Where(t => t.Code == definition.Code && t.Channel == definition.Channel && t.Language == definition.Language)
                .OrderByDescending(t => t.Version)
                .ToList();
            var latest = family.FirstOrDefault();
            if (latest is not null && latest.SubjectTemplate == definition.Subject?.Trim() && latest.BodyTemplate == definition.Body.Trim()
                && latest.Name == definition.Name && latest.Category == definition.Category)
            {
                continue;
            }

            var template = latest is null
                ? NotificationTemplate.Create(null, definition.Code, definition.Name, definition.Channel, definition.Category,
                    definition.Language, definition.Subject, definition.Body, now)
                : latest.NextVersion(latest.Version, definition.Name, definition.Category, definition.Subject, definition.Body, now);
            foreach (var active in family.Where(t => t.Status == TemplateStatus.Active))
            {
                active.Deactivate(now);
            }

            template.Activate(now);
            db.Templates.Add(template);
            changed++;
        }

        if (changed == 0)
        {
            return;
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            logger.LogInformation("Published {Count} platform default template version(s).", changed);
        }
        catch (Exception ex) when (ex is Application.Common.Exceptions.ConflictException or Application.Common.Exceptions.ConcurrencyException)
        {
            logger.LogInformation("Platform default templates were seeded by another instance.");
        }
    }
}
