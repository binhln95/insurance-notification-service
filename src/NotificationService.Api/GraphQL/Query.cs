using HotChocolate.Authorization;
using MediatR;
using NotificationService.Api.Auth;
using NotificationService.Api.GraphQL.Types;
using NotificationService.Application.Common.Models;
using NotificationService.Application.Notifications;
using NotificationService.Application.Recipients;
using NotificationService.Application.Templates;

namespace NotificationService.Api.GraphQL;

/// <summary>
/// Root query type (business document 8.1). Field names follow the document (getNotification, getNotifications, ...);
/// [GraphQLName] keeps the "get" prefix that HotChocolate would otherwise strip. Resolvers stay thin: map arguments to a MediatR
/// request and send it. A customer only ever sees its own notifications; the handlers enforce it.
/// </summary>
public sealed class Query
{
    [GraphQLName("getNotification")]
    [Authorize(Policy = Policies.ViewNotifications)]
    public Task<NotificationDto?> GetNotification(Guid id, [Service] ISender sender, CancellationToken cancellationToken) =>
        sender.Send(new GetNotificationQuery(id), cancellationToken);

    /// <summary>Notification history, newest first. A customer gets only its own.</summary>
    [GraphQLName("getNotifications")]
    [Authorize(Policy = Policies.ViewNotifications)]
    public Task<PagedResult<NotificationDto>> GetNotifications(
        [Service] ISender sender, CancellationToken cancellationToken, NotificationFilterInput? filter = null, PaginationInput? pagination = null)
    {
        var p = pagination ?? new PaginationInput();
        return sender.Send(new GetNotificationsQuery((filter ?? new NotificationFilterInput()).ToFilter(), p.Page, p.PageSize), cancellationToken);
    }

    /// <summary>A notification's delivery attempts, first attempt first.</summary>
    [GraphQLName("getNotificationDeliveries")]
    [Authorize(Policy = Policies.ViewNotifications)]
    public Task<IReadOnlyList<NotificationDeliveryDto>> GetNotificationDeliveries(
        Guid notificationId, [Service] ISender sender, CancellationToken cancellationToken) =>
        sender.Send(new GetNotificationDeliveriesQuery(notificationId), cancellationToken);

    [GraphQLName("getNotificationTemplate")]
    [Authorize(Policy = Policies.ViewTemplates)]
    public Task<NotificationTemplateDto?> GetNotificationTemplate(Guid id, [Service] ISender sender, CancellationToken cancellationToken) =>
        sender.Send(new GetNotificationTemplateQuery(id), cancellationToken);

    /// <summary>The tenant's templates and the platform defaults, by code, channel, language, newest version first.</summary>
    [GraphQLName("getNotificationTemplates")]
    [Authorize(Policy = Policies.ViewTemplates)]
    public Task<PagedResult<NotificationTemplateDto>> GetNotificationTemplates(
        [Service] ISender sender, CancellationToken cancellationToken, NotificationTemplateFilterInput? filter = null,
        PaginationInput? pagination = null)
    {
        var p = pagination ?? new PaginationInput();
        return sender.Send(new GetNotificationTemplatesQuery((filter ?? new NotificationTemplateFilterInput()).ToFilter(), p.Page, p.PageSize),
            cancellationToken);
    }

    /// <summary>Counts by status, channel and type over [from, to); default the last 7 days.</summary>
    [GraphQLName("getNotificationStatistics")]
    [Authorize(Policy = Policies.ManageNotifications)]
    public Task<NotificationStatisticsDto> GetNotificationStatistics(
        [Service] ISender sender, CancellationToken cancellationToken, DateTimeOffset? from = null, DateTimeOffset? to = null) =>
        sender.Send(new GetNotificationStatisticsQuery(from?.UtcDateTime, to?.UtcDateTime), cancellationToken);

    /// <summary>A recipient's channel preferences. A customer can read only its own.</summary>
    [GraphQLName("getNotificationPreferences")]
    [Authorize(Policy = Policies.ManagePreferences)]
    public Task<IReadOnlyList<NotificationPreferenceDto>> GetNotificationPreferences(
        Guid recipientId, [Service] ISender sender, CancellationToken cancellationToken) =>
        sender.Send(new GetNotificationPreferencesQuery(recipientId), cancellationToken);

    /// <summary>Where a recipient receives notifications, or null if it is not registered.</summary>
    [GraphQLName("getNotificationRecipient")]
    [Authorize(Policy = Policies.ManageRecipients)]
    public Task<NotificationRecipientDto?> GetNotificationRecipient(Guid recipientId, [Service] ISender sender, CancellationToken cancellationToken) =>
        sender.Send(new GetNotificationRecipientQuery(recipientId), cancellationToken);
}
