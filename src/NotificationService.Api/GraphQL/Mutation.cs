using HotChocolate.Authorization;
using MediatR;
using NotificationService.Api.Auth;
using NotificationService.Api.GraphQL.Types;
using NotificationService.Application.Notifications;
using NotificationService.Application.Recipients;
using NotificationService.Application.Templates;

namespace NotificationService.Api.GraphQL;

/// <summary>
/// Root mutation type (business document 8.2). Events are the main way notifications are created; these operations are for
/// administrators and authorized internal services. None takes free subject or body text for a recipient: sendNotification
/// only fills a template's variables.
/// </summary>
public sealed class Mutation
{
    /// <summary>
    /// Submits a template-based notification. Idempotent per idempotencyKey. Delivery happens in the background: the returned
    /// notification is PENDING (or FAILED / CANCELLED with the reason when it cannot be sent).
    /// </summary>
    [Authorize(Policy = Policies.SendNotification)]
    public Task<NotificationDto> SendNotification(SendNotificationInput input, [Service] ISender sender, CancellationToken cancellationToken) =>
        sender.Send(input.ToCommand(), cancellationToken);

    /// <summary>Retries a FAILED notification with a new round of attempts.</summary>
    [Authorize(Policy = Policies.ManageNotifications)]
    public Task<NotificationDto> RetryNotification(RetryNotificationInput input, [Service] ISender sender, CancellationToken cancellationToken) =>
        sender.Send(input.ToCommand(), cancellationToken);

    /// <summary>Stops a PENDING notification (e.g. a scheduled retry that is no longer wanted).</summary>
    [Authorize(Policy = Policies.ManageNotifications)]
    public Task<NotificationDto> CancelNotification(CancelNotificationInput input, [Service] ISender sender, CancellationToken cancellationToken) =>
        sender.Send(input.ToCommand(), cancellationToken);

    /// <summary>Version 1 of a tenant template (active by default).</summary>
    [Authorize(Policy = Policies.ManageNotifications)]
    public Task<NotificationTemplateDto> CreateNotificationTemplate(
        CreateNotificationTemplateInput input, [Service] ISender sender, CancellationToken cancellationToken) =>
        sender.Send(input.ToCommand(), cancellationToken);

    /// <summary>The next version of a template (active by default). On a platform default, creates the tenant's own copy.</summary>
    [Authorize(Policy = Policies.ManageNotifications)]
    public Task<NotificationTemplateDto> UpdateNotificationTemplate(
        UpdateNotificationTemplateInput input, [Service] ISender sender, CancellationToken cancellationToken) =>
        sender.Send(input.ToCommand(), cancellationToken);

    /// <summary>Makes this version the one in use; the family's other versions are deactivated.</summary>
    [Authorize(Policy = Policies.ManageNotifications)]
    public Task<NotificationTemplateDto> ActivateNotificationTemplate(Guid templateId, [Service] ISender sender, CancellationToken cancellationToken) =>
        sender.Send(new ActivateNotificationTemplateCommand(templateId), cancellationToken);

    /// <summary>Stops using this version; the tenant falls back to the platform default, if any.</summary>
    [Authorize(Policy = Policies.ManageNotifications)]
    public Task<NotificationTemplateDto> DeactivateNotificationTemplate(Guid templateId, [Service] ISender sender, CancellationToken cancellationToken) =>
        sender.Send(new DeactivateNotificationTemplateCommand(templateId), cancellationToken);

    /// <summary>Turns a notification type (or * for all) on or off on a channel. A customer changes only its own.</summary>
    [Authorize(Policy = Policies.ManagePreferences)]
    public Task<NotificationPreferenceDto> UpdateNotificationPreference(
        UpdateNotificationPreferenceInput input, [Service] ISender sender, CancellationToken cancellationToken) =>
        sender.Send(input.ToCommand(), cancellationToken);

    /// <summary>Registers or replaces where a recipient receives notifications (events carry ids, not addresses).</summary>
    [Authorize(Policy = Policies.ManageRecipients)]
    public Task<NotificationRecipientDto> UpsertNotificationRecipient(
        UpsertNotificationRecipientInput input, [Service] ISender sender, CancellationToken cancellationToken) =>
        sender.Send(input.ToCommand(), cancellationToken);
}
