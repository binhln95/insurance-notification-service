using NotificationService.Application;
using NotificationService.Application.Notifications;
using NotificationService.Application.Recipients;
using NotificationService.Application.Templates;
using NotificationService.Domain.Notifications;
using NotificationService.Domain.Templates;

namespace NotificationService.Api.GraphQL.Types;

// Inputs of business document 8.2. There is deliberately no input that sets a notification's status or its content.

/// <summary>Same shape as the other subgraphs' PaginationInput, so the gateway merges them.</summary>
public sealed record PaginationInput(int Page = 1, int PageSize = 20);

public sealed record NotificationFilterInput(
    NotificationStatus? Status = null,
    NotificationChannel? Channel = null,
    string? NotificationType = null,
    Guid? RecipientId = null,
    string? SourceEventId = null,
    string? CorrelationId = null,
    DateTimeOffset? CreatedFrom = null,
    DateTimeOffset? CreatedTo = null)
{
    public NotificationFilter ToFilter() =>
        new(Status, Channel, NotificationType, RecipientId, SourceEventId, CorrelationId, CreatedFrom?.UtcDateTime, CreatedTo?.UtcDateTime);
}

public sealed record NotificationTemplateFilterInput(
    string? Code = null, NotificationChannel? Channel = null, string? Language = null, TemplateStatus? Status = null, bool IncludePlatformDefaults = true)
{
    public TemplateFilter ToFilter() => new(Code, Channel, Language, Status, IncludePlatformDefaults);
}

/// <summary>One template variable, e.g. { name: "ClaimNumber", value: "CLM-2027-000042" }.</summary>
public sealed record NotificationVariableInput(string Name, string? Value);

/// <param name="TemplateCode">Default: notificationType.</param>
/// <param name="RecipientAddress">Overrides the recipient directory's address; needed when there is no recipientId.</param>
/// <param name="IdempotencyKey">Chosen by the caller; repeat the same request after a timeout to get the same notification.</param>
public sealed record SendNotificationInput(
    string NotificationType,
    string IdempotencyKey,
    NotificationChannel Channel = NotificationChannel.Email,
    Guid? RecipientId = null,
    string? RecipientAddress = null,
    string? TemplateCode = null,
    string? Language = null,
    IReadOnlyList<NotificationVariableInput>? Variables = null,
    int Priority = 5)
{
    public SendNotificationCommand ToCommand() =>
        new(NotificationType, Channel, RecipientId, RecipientAddress, TemplateCode, Language,
            (Variables ?? []).GroupBy(v => v.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Last().Value, StringComparer.OrdinalIgnoreCase),
            Priority, IdempotencyKey);
}

public sealed record CreateNotificationTemplateInput(
    string Code,
    string Name,
    string BodyTemplate,
    NotificationChannel Channel = NotificationChannel.Email,
    NotificationCategory Category = NotificationCategory.Transactional,
    string Language = "en",
    string? SubjectTemplate = null,
    bool Activate = true)
{
    public CreateNotificationTemplateCommand ToCommand() =>
        new(Code, Name, Channel, Category, Language, SubjectTemplate, BodyTemplate, Activate);
}

/// <summary>Creates the next version (versions never change). On a platform default, creates the tenant's own copy.</summary>
public sealed record UpdateNotificationTemplateInput(
    Guid TemplateId, string BodyTemplate, string? SubjectTemplate = null, string? Name = null, NotificationCategory? Category = null,
    bool Activate = true)
{
    public UpdateNotificationTemplateCommand ToCommand() => new(TemplateId, Name, Category, SubjectTemplate, BodyTemplate, Activate);
}

/// <param name="RecipientAddress">For a notification that failed without an address.</param>
public sealed record RetryNotificationInput(Guid NotificationId, string? RecipientAddress = null)
{
    public RetryNotificationCommand ToCommand() => new(NotificationId, RecipientAddress);
}

public sealed record CancelNotificationInput(Guid NotificationId, string Reason)
{
    public CancelNotificationCommand ToCommand() => new(NotificationId, Reason);
}

/// <param name="NotificationType">A notification type, or * for every type on the channel.</param>
public sealed record UpdateNotificationPreferenceInput(Guid RecipientId, string NotificationType, NotificationChannel Channel, bool IsEnabled)
{
    public UpdateNotificationPreferenceCommand ToCommand() => new(RecipientId, NotificationType, Channel, IsEnabled);
}

public sealed record UpsertNotificationRecipientInput(
    Guid RecipientId, string? DisplayName = null, string? Email = null, string? Phone = null, string? PushToken = null, string? Language = null)
{
    public UpsertNotificationRecipientCommand ToCommand() => new(RecipientId, DisplayName, Email, Phone, PushToken, Language);
}
