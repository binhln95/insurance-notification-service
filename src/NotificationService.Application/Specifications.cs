using NotificationService.Application.Common.Specifications;
using NotificationService.Domain.Notifications;
using NotificationService.Domain.Preferences;
using NotificationService.Domain.Recipients;
using NotificationService.Domain.Templates;

namespace NotificationService.Application;

// Queries the use cases need, as specifications. The tenant is never part of them: persistence filters every aggregate by the
// current tenant (templates: the tenant's own and the platform defaults).

/// <summary>The notification already created for this event, purpose and channel (idempotency).</summary>
internal sealed class NotificationFromSourceSpec : Specification<Notification>
{
    public NotificationFromSourceSpec(string sourceEventId, string notificationType, NotificationChannel channel)
        : base(n => n.SourceEventId == sourceEventId && n.NotificationType == notificationType && n.Channel == channel)
    {
    }
}

public sealed record NotificationFilter(
    NotificationStatus? Status = null,
    NotificationChannel? Channel = null,
    string? NotificationType = null,
    Guid? RecipientId = null,
    string? SourceEventId = null,
    string? CorrelationId = null,
    DateTime? CreatedFrom = null,
    DateTime? CreatedTo = null);

/// <summary>Notification history, newest first (business document 8.1 getNotifications).</summary>
internal sealed class NotificationSearchSpec : Specification<Notification>
{
    public NotificationSearchSpec(NotificationFilter filter, int? page = null, int? pageSize = null)
    {
        if (filter.Status is { } status)
        {
            Where(n => n.Status == status);
        }

        if (filter.Channel is { } channel)
        {
            Where(n => n.Channel == channel);
        }

        if (!string.IsNullOrWhiteSpace(filter.NotificationType))
        {
            var type = filter.NotificationType.Trim();
            Where(n => n.NotificationType == type);
        }

        if (filter.RecipientId is { } recipientId)
        {
            Where(n => n.RecipientId == recipientId);
        }

        if (!string.IsNullOrWhiteSpace(filter.SourceEventId))
        {
            var source = filter.SourceEventId.Trim();
            Where(n => n.SourceEventId == source);
        }

        if (!string.IsNullOrWhiteSpace(filter.CorrelationId))
        {
            var correlation = filter.CorrelationId.Trim();
            Where(n => n.CorrelationId == correlation);
        }

        if (filter.CreatedFrom is { } from)
        {
            Where(n => n.CreatedAt >= from);
        }

        if (filter.CreatedTo is { } to)
        {
            Where(n => n.CreatedAt < to);
        }

        AddOrderByDescending(n => n.CreatedAt);
        AddOrderByDescending(n => n.Id);
        if (page is { } p && pageSize is { } size)
        {
            ApplyPaging(p, size);
        }

        ApplyNoTracking();
    }
}

/// <summary>Every version of one template family of one owner (a tenant, or the platform when <paramref name="tenantId"/> is null).</summary>
internal sealed class TemplateFamilySpec : Specification<NotificationTemplate>
{
    public TemplateFamilySpec(Guid? tenantId, string code, NotificationChannel channel, string language)
        : base(t => t.TenantId == tenantId && t.Code == code && t.Channel == channel && t.Language == language) =>
        AddOrderByDescending(t => t.Version);
}

/// <summary>Active templates of a code and channel in any of <paramref name="languages"/>, the tenant's and the platform's.</summary>
internal sealed class ActiveTemplatesSpec : Specification<NotificationTemplate>
{
    public ActiveTemplatesSpec(string code, NotificationChannel channel, IReadOnlyCollection<string> languages)
        : base(t => t.Code == code && t.Channel == channel && t.Status == TemplateStatus.Active && languages.Contains(t.Language)) =>
        ApplyNoTracking();
}

public sealed record TemplateFilter(
    string? Code = null,
    NotificationChannel? Channel = null,
    string? Language = null,
    TemplateStatus? Status = null,
    bool IncludePlatformDefaults = true);

internal sealed class TemplateSearchSpec : Specification<NotificationTemplate>
{
    public TemplateSearchSpec(TemplateFilter filter, int? page = null, int? pageSize = null)
    {
        if (!string.IsNullOrWhiteSpace(filter.Code))
        {
            var code = filter.Code.Trim();
            Where(t => t.Code == code);
        }

        if (filter.Channel is { } channel)
        {
            Where(t => t.Channel == channel);
        }

        if (!string.IsNullOrWhiteSpace(filter.Language))
        {
            var language = filter.Language.Trim();
            Where(t => t.Language == language);
        }

        if (filter.Status is { } status)
        {
            Where(t => t.Status == status);
        }

        if (!filter.IncludePlatformDefaults)
        {
            Where(t => t.TenantId != null);
        }

        AddOrderBy(t => t.Code);
        AddOrderBy(t => t.Channel);
        AddOrderBy(t => t.Language);
        AddOrderByDescending(t => t.Version);
        if (page is { } p && pageSize is { } size)
        {
            ApplyPaging(p, size);
        }

        ApplyNoTracking();
    }
}

internal sealed class RecipientPreferencesSpec : Specification<NotificationPreference>
{
    public RecipientPreferencesSpec(Guid recipientId, NotificationChannel? channel = null)
        : base(p => p.RecipientId == recipientId)
    {
        if (channel is { } c)
        {
            Where(p => p.Channel == c);
        }

        AddOrderBy(p => p.Channel);
        AddOrderBy(p => p.NotificationType);
    }
}

internal sealed class PreferenceSpec : Specification<NotificationPreference>
{
    public PreferenceSpec(Guid recipientId, string notificationType, NotificationChannel channel)
        : base(p => p.RecipientId == recipientId && p.NotificationType == notificationType && p.Channel == channel)
    {
    }
}

internal sealed class RecipientSpec : Specification<NotificationRecipient>
{
    public RecipientSpec(Guid recipientId) : base(r => r.RecipientId == recipientId)
    {
    }
}
