using NotificationService.Domain.Common;
using NotificationService.Domain.Notifications;

namespace NotificationService.Domain.Recipients;

/// <summary>
/// Contact points of a customer or user, kept so that events (which carry only ids, never personal data) can be delivered.
/// Not a customer profile: only what delivery needs. Registered by the owning services or an administrator through
/// upsertNotificationRecipient; an address in the event itself takes precedence.
/// </summary>
public sealed class NotificationRecipient : AggregateRoot<Guid>
{
    private NotificationRecipient()
    {
    }

    private NotificationRecipient(Guid tenantId, Guid recipientId) : base(Uuid7.NewGuid())
    {
        Guard.NotEmpty(tenantId, "recipient.tenant_required", "Tenant");
        Guard.NotEmpty(recipientId, "recipient.id_required", "Recipient id");
        TenantId = tenantId;
        RecipientId = recipientId;
    }

    public Guid TenantId { get; private set; }

    /// <summary>The customer id (or user id) the platform's events refer to.</summary>
    public Guid RecipientId { get; private set; }

    /// <summary>Greeting name used by templates as {{RecipientName}}.</summary>
    public string? DisplayName { get; private set; }

    public string? Email { get; private set; }

    /// <summary>E.164, e.g. +6591234567.</summary>
    public string? Phone { get; private set; }

    public string? PushToken { get; private set; }

    /// <summary>Language of the templates to use, e.g. en or vi; the configured default when not set.</summary>
    public string? Language { get; private set; }

    public DateTime UpdatedAt { get; private set; }

    public static NotificationRecipient Create(Guid tenantId, Guid recipientId) => new(tenantId, recipientId);

    public void Update(string? displayName, string? email, string? phone, string? pushToken, string? language, DateTime now)
    {
        Guard.Utc(now, nameof(now));
        DisplayName = Guard.Optional(displayName, "recipient.name_invalid", "Display name", 200);
        Email = string.IsNullOrWhiteSpace(email) ? null : RecipientAddress.Normalize(NotificationChannel.Email, email);
        Phone = string.IsNullOrWhiteSpace(phone) ? null : RecipientAddress.Normalize(NotificationChannel.Sms, phone);
        PushToken = string.IsNullOrWhiteSpace(pushToken) ? null : RecipientAddress.Normalize(NotificationChannel.Push, pushToken);
        Language = string.IsNullOrWhiteSpace(language) ? null : Guard.Language(language);
        UpdatedAt = now;
    }

    public string? AddressFor(NotificationChannel channel) => channel switch
    {
        NotificationChannel.Email => Email,
        NotificationChannel.Sms => Phone,
        NotificationChannel.Push => PushToken,
        _ => null,
    };
}
