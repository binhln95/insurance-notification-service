using FluentValidation;
using MediatR;
using NotificationService.Application.Common.Interfaces;
using NotificationService.Application.Common.Messaging;
using NotificationService.Application.Common.Models;
using NotificationService.Domain.Notifications;

namespace NotificationService.Application.Notifications;

// A customer token sees only notifications addressed to that customer; staff see the whole tenant (persistence filters by tenant).

public sealed record GetNotificationQuery(Guid Id) : IQuery<NotificationDto?>;

internal sealed class GetNotificationHandler(IReadRepository<Notification, Guid> notifications, ICurrentUser user)
    : IQueryHandler<GetNotificationQuery, NotificationDto?>
{
    public async Task<NotificationDto?> Handle(GetNotificationQuery request, CancellationToken cancellationToken)
    {
        var notification = await notifications.GetByIdAsync(request.Id, cancellationToken);
        return notification is null || (user.CustomerId is { } self && notification.RecipientId != self)
            ? null
            : NotificationDto.From(notification);
    }
}

public sealed record GetNotificationsQuery(NotificationFilter Filter, int Page, int PageSize) : IQuery<PagedResult<NotificationDto>>;

internal sealed class GetNotificationsValidator : AbstractValidator<GetNotificationsQuery>
{
    public GetNotificationsValidator()
    {
        RuleFor(q => q.Page).GreaterThanOrEqualTo(1);
        RuleFor(q => q.PageSize).InclusiveBetween(1, 100);
    }
}

internal sealed class GetNotificationsHandler(IReadRepository<Notification, Guid> notifications, ICurrentUser user)
    : IQueryHandler<GetNotificationsQuery, PagedResult<NotificationDto>>
{
    public async Task<PagedResult<NotificationDto>> Handle(GetNotificationsQuery request, CancellationToken cancellationToken)
    {
        var filter = user.CustomerId is { } self ? request.Filter with { RecipientId = self } : request.Filter;
        var items = await notifications.ListAsync(new NotificationSearchSpec(filter, request.Page, request.PageSize), cancellationToken);
        var total = await notifications.CountAsync(new NotificationSearchSpec(filter), cancellationToken);
        return new PagedResult<NotificationDto>(items.Select(NotificationDto.From).ToList(), request.Page, request.PageSize, total);
    }
}

/// <summary>Delivery attempts of one notification, first attempt first (business document 8.1 getNotificationDeliveries).</summary>
public sealed record GetNotificationDeliveriesQuery(Guid NotificationId) : IQuery<IReadOnlyList<NotificationDeliveryDto>>;

internal sealed class GetNotificationDeliveriesHandler(ISender sender)
    : IQueryHandler<GetNotificationDeliveriesQuery, IReadOnlyList<NotificationDeliveryDto>>
{
    public async Task<IReadOnlyList<NotificationDeliveryDto>> Handle(GetNotificationDeliveriesQuery request, CancellationToken cancellationToken) =>
        (await sender.Send(new GetNotificationQuery(request.NotificationId), cancellationToken))?.Deliveries ?? [];
}

/// <summary>Counts by status, channel and type over [From, To), default the last 7 days.</summary>
public sealed record GetNotificationStatisticsQuery(DateTime? From, DateTime? To) : IQuery<NotificationStatisticsDto>;

/// <summary>Aggregates the tenant's notifications in the database (one grouped query, not a scan in memory).</summary>
public interface INotificationStatisticsReader
{
    Task<IReadOnlyList<NotificationCount>> CountAsync(DateTime from, DateTime to, CancellationToken cancellationToken);
}

public sealed record NotificationCount(NotificationStatus Status, NotificationChannel Channel, string NotificationType, int Count);

internal sealed class GetNotificationStatisticsHandler(INotificationStatisticsReader reader, IDateTimeProvider clock)
    : IQueryHandler<GetNotificationStatisticsQuery, NotificationStatisticsDto>
{
    public async Task<NotificationStatisticsDto> Handle(GetNotificationStatisticsQuery request, CancellationToken cancellationToken)
    {
        var to = (request.To ?? clock.UtcNow).ToUniversalTime();
        var from = (request.From ?? to.AddDays(-7)).ToUniversalTime();
        if (from >= to)
        {
            throw new Common.Exceptions.ValidationException(new Dictionary<string, string[]> { ["from"] = ["from must be before to."] });
        }

        var counts = await reader.CountAsync(from, to, cancellationToken);
        var finished = counts.Where(c => c.Status is NotificationStatus.Sent or NotificationStatus.Delivered or NotificationStatus.Failed).Sum(c => c.Count);
        var succeeded = counts.Where(c => c.Status is NotificationStatus.Sent or NotificationStatus.Delivered).Sum(c => c.Count);

        return new NotificationStatisticsDto(
            from,
            to,
            counts.Sum(c => c.Count),
            Enum.GetValues<NotificationStatus>().Select(s => new NotificationStatusCountDto(s, counts.Where(c => c.Status == s).Sum(c => c.Count))).ToList(),
            Enum.GetValues<NotificationChannel>().Select(ch => new NotificationChannelCountDto(
                ch, counts.Where(c => c.Channel == ch).Sum(c => c.Count), Failed(counts.Where(c => c.Channel == ch)))).ToList(),
            counts.GroupBy(c => c.NotificationType)
                .Select(g => new NotificationTypeCountDto(g.Key, g.Sum(c => c.Count), Failed(g)))
                .OrderByDescending(t => t.Count)
                .ToList())
        {
            SuccessRate = finished == 0 ? null : Math.Round(succeeded / (double)finished, 4),
        };
    }

    private static int Failed(IEnumerable<NotificationCount> counts) => counts.Where(c => c.Status == NotificationStatus.Failed).Sum(c => c.Count);
}
