using FluentValidation;
using NotificationService.Application.Common.Interfaces;
using NotificationService.Application.Common.Messaging;
using NotificationService.Domain.Notifications;
using NotificationService.Domain.Preferences;
using NotificationService.Domain.Recipients;

namespace NotificationService.Application.Recipients;

// ------------------------------------------------------------------------------------------------- preferences

public sealed record NotificationPreferenceDto(
    Guid Id, Guid RecipientId, string NotificationType, NotificationChannel Channel, bool IsEnabled, DateTime UpdatedAt, Guid? UpdatedBy)
{
    public static NotificationPreferenceDto From(NotificationPreference p) =>
        new(p.Id, p.RecipientId, p.NotificationType, p.Channel, p.IsEnabled, p.UpdatedAt, p.UpdatedBy);
}

/// <summary>
/// Turns one notification type ("*" for all) on or off on one channel for a recipient (business document 8.2). A customer changes
/// only its own; mandatory security messages are sent regardless.
/// </summary>
public sealed record UpdateNotificationPreferenceCommand(Guid RecipientId, string NotificationType, NotificationChannel Channel, bool IsEnabled)
    : ICommand<NotificationPreferenceDto>;

internal sealed class UpdateNotificationPreferenceValidator : AbstractValidator<UpdateNotificationPreferenceCommand>
{
    public UpdateNotificationPreferenceValidator()
    {
        RuleFor(c => c.RecipientId).NotEmpty();
        RuleFor(c => c.NotificationType).NotEmpty().MaximumLength(100);
    }
}

internal sealed class UpdateNotificationPreferenceHandler(
    IRepository<NotificationPreference, Guid> preferences,
    IUnitOfWork unitOfWork,
    ITenantContext tenant,
    ICurrentUser user,
    IDateTimeProvider clock)
    : ICommandHandler<UpdateNotificationPreferenceCommand, NotificationPreferenceDto>
{
    public async Task<NotificationPreferenceDto> Handle(UpdateNotificationPreferenceCommand request, CancellationToken cancellationToken)
    {
        user.EnsureCanAccessRecipient(request.RecipientId);
        var type = request.NotificationType.Trim();
        var preference = await preferences.FirstOrDefaultAsync(new PreferenceSpec(request.RecipientId, type, request.Channel), cancellationToken);
        if (preference is null)
        {
            preference = NotificationPreference.Create(
                tenant.RequireTenantId(), request.RecipientId, type, request.Channel, request.IsEnabled, user.ActorId(), clock.UtcNow);
            preferences.Add(preference);
        }
        else
        {
            preference.Set(request.IsEnabled, user.ActorId(), clock.UtcNow);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return NotificationPreferenceDto.From(preference);
    }
}

public sealed record GetNotificationPreferencesQuery(Guid RecipientId) : IQuery<IReadOnlyList<NotificationPreferenceDto>>;

internal sealed class GetNotificationPreferencesHandler(IReadRepository<NotificationPreference, Guid> preferences, ICurrentUser user)
    : IQueryHandler<GetNotificationPreferencesQuery, IReadOnlyList<NotificationPreferenceDto>>
{
    public async Task<IReadOnlyList<NotificationPreferenceDto>> Handle(GetNotificationPreferencesQuery request, CancellationToken cancellationToken)
    {
        user.EnsureCanAccessRecipient(request.RecipientId);
        var items = await preferences.ListAsync(new RecipientPreferencesSpec(request.RecipientId), cancellationToken);
        return items.Select(NotificationPreferenceDto.From).ToList();
    }
}

// ------------------------------------------------------------------------------------------------- recipient directory

public sealed record NotificationRecipientDto(
    Guid Id, Guid RecipientId, string? DisplayName, string? Email, string? Phone, bool HasPushToken, string? Language, DateTime UpdatedAt)
{
    public static NotificationRecipientDto From(NotificationRecipient r) =>
        new(r.Id, r.RecipientId, r.DisplayName, r.Email, r.Phone, r.PushToken is not null, r.Language, r.UpdatedAt);
}

/// <summary>
/// Registers or replaces a recipient's contact points. The platform's events carry ids, not addresses, so this is how
/// notifications find where to go (the owning services or an administrator keep it current). Every field is replaced: send the
/// full set.
/// </summary>
public sealed record UpsertNotificationRecipientCommand(
    Guid RecipientId, string? DisplayName, string? Email, string? Phone, string? PushToken, string? Language)
    : ICommand<NotificationRecipientDto>;

internal sealed class UpsertNotificationRecipientValidator : AbstractValidator<UpsertNotificationRecipientCommand>
{
    public UpsertNotificationRecipientValidator()
    {
        RuleFor(c => c.RecipientId).NotEmpty();
        RuleFor(c => c).Must(c => c.Email is not null || c.Phone is not null || c.PushToken is not null)
            .WithName("contact").WithMessage("Give at least one of email, phone or pushToken.");
    }
}

internal sealed class UpsertNotificationRecipientHandler(
    IRepository<NotificationRecipient, Guid> recipients,
    IUnitOfWork unitOfWork,
    ITenantContext tenant,
    IDateTimeProvider clock)
    : ICommandHandler<UpsertNotificationRecipientCommand, NotificationRecipientDto>
{
    public async Task<NotificationRecipientDto> Handle(UpsertNotificationRecipientCommand request, CancellationToken cancellationToken)
    {
        var recipient = await recipients.FirstOrDefaultAsync(new RecipientSpec(request.RecipientId), cancellationToken);
        if (recipient is null)
        {
            recipient = NotificationRecipient.Create(tenant.RequireTenantId(), request.RecipientId);
            recipients.Add(recipient);
        }

        recipient.Update(request.DisplayName, request.Email, request.Phone, request.PushToken, request.Language, clock.UtcNow);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return NotificationRecipientDto.From(recipient);
    }
}

public sealed record GetNotificationRecipientQuery(Guid RecipientId) : IQuery<NotificationRecipientDto?>;

internal sealed class GetNotificationRecipientHandler(IReadRepository<NotificationRecipient, Guid> recipients, ICurrentUser user)
    : IQueryHandler<GetNotificationRecipientQuery, NotificationRecipientDto?>
{
    public async Task<NotificationRecipientDto?> Handle(GetNotificationRecipientQuery request, CancellationToken cancellationToken)
    {
        user.EnsureCanAccessRecipient(request.RecipientId);
        return await recipients.FirstOrDefaultAsync(new RecipientSpec(request.RecipientId), cancellationToken) is { } r
            ? NotificationRecipientDto.From(r)
            : null;
    }
}
