using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NotificationService.Domain.Notifications;
using NotificationService.Domain.Preferences;
using NotificationService.Domain.Recipients;
using NotificationService.Domain.Templates;
using NotificationService.Infrastructure.Persistence.Converters;
using NotificationService.Infrastructure.Persistence.Inbox;

namespace NotificationService.Infrastructure.Persistence.Configurations;

/// <summary>Tables 5.1 notifications and 5.3 notification_deliveries (owned: loaded and saved with their notification).</summary>
internal sealed class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    public void Configure(EntityTypeBuilder<Notification> builder)
    {
        builder.ToTable("notifications", t =>
        {
            t.HasCheckConstraint("ck_notifications_status", EnumCheck.In<NotificationStatus>("status"));
            t.HasCheckConstraint("ck_notifications_channel", EnumCheck.In<NotificationChannel>("channel"));
            t.HasCheckConstraint("ck_notifications_category", EnumCheck.In<NotificationCategory>("category"));
            t.HasCheckConstraint("ck_notifications_priority", "priority BETWEEN 1 AND 9");
        });
        builder.HasKey(n => n.Id);
        builder.Property(n => n.Id).ValueGeneratedNever();
        builder.Property(n => n.NotificationType).HasMaxLength(100);
        builder.Property(n => n.RecipientAddress).HasMaxLength(RecipientAddress.MaxLength);
        builder.Property(n => n.Language).HasMaxLength(10);
        builder.Property(n => n.Subject).HasMaxLength(Notification.SubjectMaxLength);
        builder.Property(n => n.Content).HasColumnType("text");
        builder.Property(n => n.CorrelationId).HasMaxLength(100);
        builder.Property(n => n.SourceEventId).HasMaxLength(200);
        builder.Property(n => n.SourceEventType).HasMaxLength(200);
        builder.Property(n => n.ProviderMessageId).HasMaxLength(200);
        builder.Property(n => n.FailureCode).HasMaxLength(100);
        builder.Property(n => n.FailureReason).HasMaxLength(Notification.FailureReasonMaxLength);

        // Idempotency (5.1): one notification per event, purpose and channel, whatever the number of redeliveries.
        builder.HasIndex(n => new { n.TenantId, n.SourceEventId, n.NotificationType, n.Channel }).IsUnique()
            .HasDatabaseName(NotificationDbContext.SourceIndex);
        builder.HasIndex(n => new { n.TenantId, n.RecipientId, n.CreatedAt }).HasDatabaseName("ix_notifications_tenant_id_recipient_id_created_at");
        builder.HasIndex(n => new { n.TenantId, n.Status, n.CreatedAt }).HasDatabaseName("ix_notifications_tenant_id_status_created_at");
        builder.HasIndex(n => new { n.TenantId, n.NotificationType, n.CreatedAt }).HasDatabaseName("ix_notifications_tenant_id_notification_type_created_at");
        // The delivery worker's queue: only what still has to be (re)tried.
        builder.HasIndex(n => new { n.NextAttemptAt, n.Priority })
            .HasFilter("status IN ('pending', 'processing')")
            .HasDatabaseName("ix_notifications_due");
        builder.HasIndex(n => n.ProviderMessageId).HasFilter("provider_message_id IS NOT NULL")
            .HasDatabaseName("ix_notifications_provider_message_id");

        builder.OwnsMany(n => n.Deliveries, d =>
        {
            d.ToTable("notification_deliveries", t =>
                t.HasCheckConstraint("ck_notification_deliveries_status", EnumCheck.In<DeliveryAttemptStatus>("status")));
            d.WithOwner().HasForeignKey(x => x.NotificationId);
            d.HasKey(x => x.Id);
            d.Property(x => x.Id).ValueGeneratedNever();
            d.Property(x => x.Provider).HasMaxLength(50);
            d.Property(x => x.ProviderMessageId).HasMaxLength(200);
            d.Property(x => x.ErrorCode).HasMaxLength(100);
            d.Property(x => x.ErrorMessage).HasMaxLength(NotificationDelivery.ErrorMessageMaxLength);
            d.HasIndex(x => new { x.NotificationId, x.AttemptNumber }).IsUnique()
                .HasDatabaseName("ux_notification_deliveries_notification_id_attempt_number");
        });
        builder.Navigation(n => n.Deliveries).HasField("_deliveries").UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

/// <summary>Table 5.2. Platform defaults have tenant_id NULL; NULLs compare equal in the unique indexes (PostgreSQL 15+).</summary>
internal sealed class NotificationTemplateConfiguration : IEntityTypeConfiguration<NotificationTemplate>
{
    public void Configure(EntityTypeBuilder<NotificationTemplate> builder)
    {
        builder.ToTable("notification_templates", t =>
        {
            t.HasCheckConstraint("ck_notification_templates_status", EnumCheck.In<TemplateStatus>("status"));
            t.HasCheckConstraint("ck_notification_templates_channel", EnumCheck.In<NotificationChannel>("channel"));
            t.HasCheckConstraint("ck_notification_templates_version", "version >= 1");
        });
        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).ValueGeneratedNever();
        builder.Property(t => t.Code).HasMaxLength(100);
        builder.Property(t => t.Name).HasMaxLength(200);
        builder.Property(t => t.Language).HasMaxLength(10);
        builder.Property(t => t.SubjectTemplate).HasColumnType("text");
        builder.Property(t => t.BodyTemplate).HasColumnType("text");
        builder.Ignore(t => t.IsPlatformDefault);

        builder.HasIndex(t => new { t.TenantId, t.Code, t.Channel, t.Language, t.Version }).IsUnique().AreNullsDistinct(false)
            .HasDatabaseName(NotificationDbContext.TemplateVersionIndex);
        // At most one active version per family.
        builder.HasIndex(t => new { t.TenantId, t.Code, t.Channel, t.Language }).IsUnique().AreNullsDistinct(false)
            .HasFilter("status = 'active'")
            .HasDatabaseName(NotificationDbContext.ActiveTemplateIndex);
    }
}

/// <summary>Table 5.4.</summary>
internal sealed class NotificationPreferenceConfiguration : IEntityTypeConfiguration<NotificationPreference>
{
    public void Configure(EntityTypeBuilder<NotificationPreference> builder)
    {
        builder.ToTable("notification_preferences", t =>
            t.HasCheckConstraint("ck_notification_preferences_channel", EnumCheck.In<NotificationChannel>("channel")));
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedNever();
        builder.Property(p => p.NotificationType).HasMaxLength(100);
        builder.HasIndex(p => new { p.TenantId, p.RecipientId, p.NotificationType, p.Channel }).IsUnique()
            .HasDatabaseName(NotificationDbContext.PreferenceIndex);
    }
}

/// <summary>Recipient directory: contact points, since events carry ids only.</summary>
internal sealed class NotificationRecipientConfiguration : IEntityTypeConfiguration<NotificationRecipient>
{
    public void Configure(EntityTypeBuilder<NotificationRecipient> builder)
    {
        builder.ToTable("notification_recipients");
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.Property(r => r.DisplayName).HasMaxLength(200);
        builder.Property(r => r.Email).HasMaxLength(320);
        builder.Property(r => r.Phone).HasMaxLength(20);
        builder.Property(r => r.PushToken).HasMaxLength(RecipientAddress.MaxLength);
        builder.Property(r => r.Language).HasMaxLength(10);
        builder.HasIndex(r => new { r.TenantId, r.RecipientId }).IsUnique().HasDatabaseName(NotificationDbContext.RecipientIndex);
    }
}

/// <summary>Table 5.5 notification_event_inbox.</summary>
internal sealed class InboxMessageConfiguration : IEntityTypeConfiguration<InboxMessage>
{
    public void Configure(EntityTypeBuilder<InboxMessage> builder)
    {
        builder.ToTable("notification_event_inbox");
        builder.HasKey(m => m.Id);
        builder.Property(m => m.Id).ValueGeneratedNever();
        builder.Property(m => m.EventId).HasMaxLength(200);
        builder.Property(m => m.EventType).HasMaxLength(200);
        builder.Property(m => m.Source).HasMaxLength(100);
        builder.Property(m => m.Status).HasMaxLength(20);
        builder.Property(m => m.Error).HasMaxLength(2000);
        builder.HasIndex(m => m.EventId).IsUnique().HasDatabaseName(InboxMessage.EventIdIndex);
    }
}
