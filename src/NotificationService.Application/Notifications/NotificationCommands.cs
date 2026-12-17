using FluentValidation;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NotificationService.Application.Common.Exceptions;
using NotificationService.Application.Common.Interfaces;
using NotificationService.Application.Common.Messaging;
using NotificationService.Domain.Common;
using NotificationService.Domain.Notifications;

namespace NotificationService.Application.Notifications;

// ------------------------------------------------------------------------------------------------- sendNotification

/// <summary>
/// A manual notification request from an authorized internal service or user (business document 8.2). Always template-based:
/// the caller supplies the template's variables, never free subject or body text, so this API cannot be used to send arbitrary
/// content to arbitrary addresses. Idempotent per <see cref="IdempotencyKey"/>.
/// </summary>
public sealed record SendNotificationCommand(
    string NotificationType,
    NotificationChannel Channel,
    Guid? RecipientId,
    string? RecipientAddress,
    string? TemplateCode,
    string? Language,
    IReadOnlyDictionary<string, string?> Variables,
    int Priority,
    string IdempotencyKey) : ICommand<NotificationDto>;

internal sealed class SendNotificationValidator : AbstractValidator<SendNotificationCommand>
{
    public SendNotificationValidator()
    {
        RuleFor(c => c.NotificationType).NotEmpty().MaximumLength(100);
        RuleFor(c => c.TemplateCode).MaximumLength(100);
        RuleFor(c => c.IdempotencyKey).NotEmpty().MaximumLength(150);
        RuleFor(c => c.Priority).InclusiveBetween(1, 9);
        RuleFor(c => c).Must(c => c.RecipientId is not null || !string.IsNullOrWhiteSpace(c.RecipientAddress))
            .WithName("recipient").WithMessage("Give a recipientId, a recipientAddress, or both.");
        RuleFor(c => c.Variables).Must(v => v.Count <= 100).WithMessage("At most 100 variables.");
        RuleForEach(c => c.Variables).Must(v => v.Key.Length <= 100 && (v.Value?.Length ?? 0) <= 10_000)
            .WithMessage("Variable names are at most 100 characters, values at most 10000.");
    }
}

internal sealed class SendNotificationHandler(
    NotificationComposer composer,
    IRepository<Notification, Guid> notifications,
    IUnitOfWork unitOfWork,
    ITenantContext tenant,
    ICurrentUser user,
    ICorrelationContext correlation,
    INotificationMetrics metrics)
    : ICommandHandler<SendNotificationCommand, NotificationDto>
{
    public async Task<NotificationDto> Handle(SendNotificationCommand request, CancellationToken cancellationToken)
    {
        var sourceEventId = $"manual:{request.IdempotencyKey.Trim()}";
        var spec = new NotificationFromSourceSpec(sourceEventId, request.NotificationType.Trim(), request.Channel);
        if (await notifications.FirstOrDefaultAsync(spec, cancellationToken) is { } existing)
        {
            return NotificationDto.From(existing);
        }

        var notification = await composer.ComposeAsync(new CompositionRequest(
            tenant.RequireTenantId(),
            request.NotificationType.Trim(),
            string.IsNullOrWhiteSpace(request.TemplateCode) ? request.NotificationType.Trim() : request.TemplateCode.Trim(),
            request.Channel,
            request.RecipientId,
            request.RecipientAddress,
            request.Language,
            request.Variables,
            sourceEventId,
            SourceEventType: null,
            request.Priority,
            correlation.CorrelationId,
            user.ActorId()), cancellationToken);

        notifications.Add(notification);
        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (ConflictException)
        {
            // The same request arrived twice at once; the other one created it.
            return NotificationDto.From((await notifications.FirstOrDefaultAsync(spec, cancellationToken))!);
        }

        metrics.Created(notification.NotificationType, notification.Channel, notification.Status);
        return NotificationDto.From(notification);
    }
}

// ------------------------------------------------------------------------------------------------- delivery (background)

/// <summary>
/// One delivery attempt of a notification the worker took (status Processing): asks the channel's provider and records the
/// outcome. Sent by the delivery worker in the notification's tenant scope, never by the API.
/// </summary>
public sealed record DeliverNotificationCommand(Guid NotificationId) : ICommand<DeliveryAttemptStatus?>;

internal sealed class DeliverNotificationHandler(
    IRepository<Notification, Guid> notifications,
    IUnitOfWork unitOfWork,
    INotificationProviderFactory providers,
    IDateTimeProvider clock,
    IRandomSource random,
    INotificationMetrics metrics,
    IOptions<NotificationOptions> options,
    ILogger<DeliverNotificationHandler> logger)
    : ICommandHandler<DeliverNotificationCommand, DeliveryAttemptStatus?>
{
    public async Task<DeliveryAttemptStatus?> Handle(DeliverNotificationCommand request, CancellationToken cancellationToken)
    {
        var notification = await notifications.GetByIdAsync(request.NotificationId, cancellationToken);
        if (notification is not { Status: NotificationStatus.Processing })
        {
            return null; // cancelled or handled meanwhile
        }

        var provider = providers.For(notification.Channel);
        var attemptedAt = clock.UtcNow;
        DeliveryOutcome outcome;
        if (provider is null)
        {
            outcome = DeliveryOutcome.Permanent("provider.not_configured", $"No provider is configured for {notification.Channel}.");
        }
        else
        {
            try
            {
                outcome = await provider.SendAsync(new NotificationMessage(
                    notification.Id, notification.TenantId, notification.NotificationType, notification.Channel,
                    notification.RecipientAddress!, notification.Subject, notification.Content!, notification.CorrelationId), cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                // A provider should classify its own errors; anything that escapes is treated as temporary.
                logger.LogWarning(ex, "Provider {Provider} threw for notification {NotificationId}.", provider.Name, notification.Id);
                outcome = DeliveryOutcome.Transient("provider.error", ex.Message);
            }
        }

        var providerName = provider?.Name ?? "none";
        notification.RecordAttempt(providerName, outcome, attemptedAt, clock.UtcNow, options.Value.RetryPolicy(), random.NextDouble());
        await unitOfWork.SaveChangesAsync(cancellationToken);

        metrics.Attempted(notification.Channel, providerName, outcome.Status);
        logger.Log(
            outcome.Status is DeliveryAttemptStatus.Accepted or DeliveryAttemptStatus.Delivered ? LogLevel.Information : LogLevel.Warning,
            "Notification {NotificationId} ({NotificationType}, {Channel}) attempt {Attempt} via {Provider}: {Outcome} {ErrorCode} → {Status}",
            notification.Id, notification.NotificationType, notification.Channel, notification.Deliveries.Count, providerName,
            outcome.Status, outcome.ErrorCode, notification.Status);
        return outcome.Status;
    }
}

/// <summary>A provider's later feedback (SES delivery, bounce, complaint) for an accepted message.</summary>
public sealed record ApplyDeliveryFeedbackCommand(
    Guid NotificationId, DeliveryFeedback Feedback, DateTime At, string? DetailCode, string? Detail) : ICommand<bool>;

internal sealed class ApplyDeliveryFeedbackHandler(IRepository<Notification, Guid> notifications, IUnitOfWork unitOfWork)
    : ICommandHandler<ApplyDeliveryFeedbackCommand, bool>
{
    public async Task<bool> Handle(ApplyDeliveryFeedbackCommand request, CancellationToken cancellationToken)
    {
        var notification = await notifications.GetByIdAsync(request.NotificationId, cancellationToken)
                           ?? throw new NotFoundException("Notification", request.NotificationId);
        if (!notification.ApplyFeedback(request.Feedback, request.At, request.DetailCode, request.Detail))
        {
            return false;
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return true;
    }
}

// ------------------------------------------------------------------------------------------------- operator actions

/// <summary>Retries an eligible Failed notification (business document 8.2 retryNotification).</summary>
/// <param name="RecipientAddress">For a notification that failed for want of an address; default: the recipient directory's.</param>
public sealed record RetryNotificationCommand(Guid NotificationId, string? RecipientAddress) : ICommand<NotificationDto>;

internal sealed class RetryNotificationHandler(
    IRepository<Notification, Guid> notifications,
    IReadRepository<Domain.Recipients.NotificationRecipient, Guid> recipients,
    IUnitOfWork unitOfWork,
    IDateTimeProvider clock)
    : ICommandHandler<RetryNotificationCommand, NotificationDto>
{
    public async Task<NotificationDto> Handle(RetryNotificationCommand request, CancellationToken cancellationToken)
    {
        var notification = await notifications.GetByIdAsync(request.NotificationId, cancellationToken)
                           ?? throw new NotFoundException("Notification", request.NotificationId);

        var address = request.RecipientAddress;
        if (string.IsNullOrWhiteSpace(address) && notification.RecipientAddress is null && notification.RecipientId is { } recipientId)
        {
            var recipient = await recipients.FirstOrDefaultAsync(new RecipientSpec(recipientId), cancellationToken);
            address = recipient?.AddressFor(notification.Channel);
        }

        notification.Retry(clock.UtcNow, address);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return NotificationDto.From(notification);
    }
}

public sealed record CancelNotificationCommand(Guid NotificationId, string Reason) : ICommand<NotificationDto>;

internal sealed class CancelNotificationValidator : AbstractValidator<CancelNotificationCommand>
{
    public CancelNotificationValidator() => RuleFor(c => c.Reason).NotEmpty().MaximumLength(Notification.FailureReasonMaxLength);
}

internal sealed class CancelNotificationHandler(IRepository<Notification, Guid> notifications, IUnitOfWork unitOfWork, IDateTimeProvider clock)
    : ICommandHandler<CancelNotificationCommand, NotificationDto>
{
    public async Task<NotificationDto> Handle(CancelNotificationCommand request, CancellationToken cancellationToken)
    {
        var notification = await notifications.GetByIdAsync(request.NotificationId, cancellationToken)
                           ?? throw new NotFoundException("Notification", request.NotificationId);
        notification.Cancel(request.Reason, clock.UtcNow);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return NotificationDto.From(notification);
    }
}
