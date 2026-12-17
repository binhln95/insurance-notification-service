using NotificationService.Domain.Common;
using NotificationService.Domain.Notifications;

namespace NotificationService.Domain.Preferences;

/// <summary>
/// A recipient's choice for one notification type (or <see cref="AllTypes"/>) on one channel (business document 3.6, table 5.4).
/// Deliberately simple: the platform's full communication-preference profile, if it is ever needed, belongs to Customer.
/// </summary>
public sealed class NotificationPreference : AggregateRoot<Guid>
{
    /// <summary>Notification type that matches every type: "no SMS at all".</summary>
    public const string AllTypes = "*";

    private NotificationPreference()
    {
    }

    private NotificationPreference(Guid tenantId, Guid recipientId, string notificationType, NotificationChannel channel) : base(Uuid7.NewGuid())
    {
        Guard.NotEmpty(tenantId, "preference.tenant_required", "Tenant");
        Guard.NotEmpty(recipientId, "preference.recipient_required", "Recipient");
        TenantId = tenantId;
        RecipientId = recipientId;
        NotificationType = notificationType == AllTypes
            ? AllTypes
            : Guard.Identifier(notificationType, "preference.type_invalid", "Notification type");
        Channel = channel;
    }

    public Guid TenantId { get; private set; }

    public Guid RecipientId { get; private set; }

    public string NotificationType { get; private set; } = null!;

    public NotificationChannel Channel { get; private set; }

    public bool IsEnabled { get; private set; }

    public DateTime UpdatedAt { get; private set; }

    public Guid? UpdatedBy { get; private set; }

    public static NotificationPreference Create(
        Guid tenantId, Guid recipientId, string notificationType, NotificationChannel channel, bool isEnabled, Guid? updatedBy, DateTime now)
    {
        var preference = new NotificationPreference(tenantId, recipientId, notificationType, channel);
        preference.Set(isEnabled, updatedBy, now);
        return preference;
    }

    public void Set(bool isEnabled, Guid? updatedBy, DateTime now)
    {
        Guard.Utc(now, nameof(now));
        IsEnabled = isEnabled;
        UpdatedBy = updatedBy;
        UpdatedAt = now;
    }
}

/// <summary>Whether a recipient's preferences allow a notification (business document 3.6).</summary>
public static class PreferencePolicy
{
    /// <param name="preferences">The recipient's preferences on <paramref name="channel"/>, any type.</param>
    /// <param name="mandatory">Types that are always sent (security messages such as PasswordReset).</param>
    /// <returns><c>null</c> when allowed; otherwise why not.</returns>
    public static string? Blocks(
        NotificationCategory category, string notificationType, NotificationChannel channel,
        IEnumerable<NotificationPreference> preferences, ICollection<string> mandatory)
    {
        if (mandatory.Contains(notificationType))
        {
            return null;
        }

        var relevant = preferences.Where(p => p.Channel == channel).ToList();
        var choice = relevant.FirstOrDefault(p => string.Equals(p.NotificationType, notificationType, StringComparison.OrdinalIgnoreCase))
                     ?? relevant.FirstOrDefault(p => p.NotificationType == NotificationPreference.AllTypes);

        return category switch
        {
            // Consent is opt-in: no recorded "yes" means no.
            NotificationCategory.Marketing when choice is not { IsEnabled: true } =>
                $"No marketing consent for {notificationType} on {channel}.",
            // Operational messages go out unless the recipient turned them off.
            NotificationCategory.Transactional when choice is { IsEnabled: false } =>
                $"The recipient turned off {notificationType} on {channel}.",
            _ => null,
        };
    }
}
