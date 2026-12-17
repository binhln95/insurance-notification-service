using Microsoft.EntityFrameworkCore;
using Npgsql;
using NotificationService.Application.Common.Exceptions;
using NotificationService.Application.Common.Interfaces;
using NotificationService.Domain.Common;
using NotificationService.Domain.Notifications;
using NotificationService.Domain.Preferences;
using NotificationService.Domain.Recipients;
using NotificationService.Domain.Templates;
using NotificationService.Infrastructure.Persistence.Converters;
using NotificationService.Infrastructure.Persistence.Inbox;

namespace NotificationService.Infrastructure.Persistence;

/// <summary>
/// The service's own database (schema <c>notification</c>, business document 5): notifications and their deliveries, templates,
/// preferences, the recipient directory and the event inbox.
/// </summary>
public sealed class NotificationDbContext(DbContextOptions<NotificationDbContext> options, ITenantContext tenantContext)
    : DbContext(options), IUnitOfWork
{
    public const string Schema = "notification";

    /// <summary>PostgreSQL's row version (system column xmin), the optimistic-concurrency token of every aggregate.</summary>
    public const string RowVersion = "xmin";

    internal const string SourceIndex = "ux_notifications_tenant_id_source_event_id_notification_type_channel";
    internal const string TemplateVersionIndex = "ux_notification_templates_family_version";
    internal const string ActiveTemplateIndex = "ux_notification_templates_family_active";
    internal const string PreferenceIndex = "ux_notification_preferences_tenant_id_recipient_id_notification_type_channel";
    internal const string RecipientIndex = "ux_notification_recipients_tenant_id_recipient_id";

    /// <summary>Unique indexes that back business rules, and the conflict each violation means.</summary>
    private static readonly Dictionary<string, (string Code, string Message)> UniqueRules = new()
    {
        [SourceIndex] = ("notification.duplicate", "This event or request already created its notification."),
        [TemplateVersionIndex] = ("template.version_conflict", "Another request created this template version first. Retry."),
        [ActiveTemplateIndex] = ("template.active_conflict", "Another version was activated at the same time. Retry."),
        [PreferenceIndex] = ("preference.duplicate", "The preference was just created by another request. Retry."),
        [RecipientIndex] = ("recipient.duplicate", "The recipient was just registered by another request. Retry."),
    };

    public DbSet<Notification> Notifications => Set<Notification>();

    public DbSet<NotificationTemplate> Templates => Set<NotificationTemplate>();

    public DbSet<NotificationPreference> Preferences => Set<NotificationPreference>();

    public DbSet<NotificationRecipient> Recipients => Set<NotificationRecipient>();

    public DbSet<InboxMessage> InboxMessages => Set<InboxMessage>();

    /// <summary>Read by the tenant query filters, per query. <c>null</c> (no tenant) matches no tenant's rows.</summary>
    private Guid? CurrentTenantId => tenantContext.TenantId;

    public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            return await base.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new ConcurrencyException(ex);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
                                           {
                                               SqlState: PostgresErrorCodes.UniqueViolation,
                                               ConstraintName: { } constraint,
                                           }
                                           && UniqueRules.ContainsKey(constraint))
        {
            var rule = UniqueRules[((PostgresException)ex.InnerException).ConstraintName!];
            throw new ConflictException(rule.Code, rule.Message, ex);
        }
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        Enum<NotificationChannel>(configurationBuilder);
        Enum<NotificationStatus>(configurationBuilder);
        Enum<NotificationCategory>(configurationBuilder);
        Enum<DeliveryAttemptStatus>(configurationBuilder);
        Enum<TemplateStatus>(configurationBuilder);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(NotificationDbContext).Assembly);

        modelBuilder.Entity<Notification>().HasQueryFilter(n => n.TenantId == CurrentTenantId);
        // A tenant sees its own templates and the platform defaults (tenant_id NULL).
        modelBuilder.Entity<NotificationTemplate>().HasQueryFilter(t => t.TenantId == CurrentTenantId || t.TenantId == null);
        modelBuilder.Entity<NotificationPreference>().HasQueryFilter(p => p.TenantId == CurrentTenantId);
        modelBuilder.Entity<NotificationRecipient>().HasQueryFilter(r => r.TenantId == CurrentTenantId);

        foreach (var entityType in modelBuilder.Model.GetEntityTypes()
                     .Where(t => typeof(IAggregateRoot).IsAssignableFrom(t.ClrType))
                     .ToList())
        {
            modelBuilder.Entity(entityType.ClrType).Property<uint>(RowVersion).IsRowVersion();
        }
    }

    private static void Enum<TEnum>(ModelConfigurationBuilder builder)
        where TEnum : struct, System.Enum =>
        builder.Properties<TEnum>().HaveConversion<SnakeCaseEnumConverter<TEnum>>().HaveMaxLength(30);
}
