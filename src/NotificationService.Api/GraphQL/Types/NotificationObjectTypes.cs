using HotChocolate.ApolloFederation.Types;
using MediatR;
using NotificationService.Api.Auth;
using NotificationService.Application;
using NotificationService.Application.Common.Models;
using NotificationService.Application.Notifications;
using NotificationService.Application.Recipients;
using NotificationService.Application.Templates;
using NotificationService.Domain.Notifications;
using NotificationService.Domain.Templates;

namespace NotificationService.Api.GraphQL.Types;

// Every type name starts with "Notification": the gateway composes all subgraphs into one schema, where names must not collide.

/// <summary>GraphQL <c>Notification</c>: a federation entity keyed by <c>id</c>.</summary>
public sealed class NotificationObjectType : ObjectType<NotificationDto>
{
    protected override void Configure(IObjectTypeDescriptor<NotificationDto> descriptor)
    {
        descriptor.Name("Notification");
        descriptor.Description("A message the platform intends to deliver to one recipient on one channel, with its delivery attempts.");
        descriptor.Authorize(Policies.ViewNotifications);
        descriptor.Key("id").ResolveReferenceWith(_ => ResolveReferenceAsync(default, default!, default));

        descriptor.Field(n => n.NotificationType).Description("Stable business purpose, e.g. PaymentConfirmation.");
        descriptor.Field(n => n.Status).Description("SENT means the provider accepted it; DELIVERED needs the provider's confirmation.");
        descriptor.Field(n => n.RecipientAddress).Description("Email, E.164 phone number or push token. Null when it could not be resolved.");
        descriptor.Field(n => n.TemplateVersion).Description("The exact template version the content was rendered from.");
        descriptor.Field(n => n.Content).Description("The rendered message (HTML for email).");
        descriptor.Field(n => n.Priority).Description("1 (most urgent) to 9.");
        descriptor.Field(n => n.SourceEventId).Description("The event that caused it, or manual:<idempotencyKey> for sendNotification.");
        descriptor.Field(n => n.NextAttemptAt).Description("PENDING: when the next attempt is due (a scheduled retry).");
        descriptor.Field(n => n.AttemptCount).Description("Delivery attempts so far, manual retries included.");
        descriptor.Field(n => n.FailureCode).Description("Why it failed, was cancelled, or the last transient error, e.g. recipient.unresolved, ses.message_rejected.");
        descriptor.Field(n => n.Deliveries).Description("Every delivery attempt, first attempt first.");
    }

    private static Task<NotificationDto?> ResolveReferenceAsync(Guid id, [Service] ISender sender, CancellationToken cancellationToken) =>
        sender.Send(new GetNotificationQuery(id), cancellationToken);
}

public sealed class NotificationDeliveryObjectType : ObjectType<NotificationDeliveryDto>
{
    protected override void Configure(IObjectTypeDescriptor<NotificationDeliveryDto> descriptor)
    {
        descriptor.Name("NotificationDelivery");
        descriptor.Description("One attempt to hand the notification to a provider.");
        descriptor.Field(d => d.Provider).Description("e.g. ses, sns-sms, development.");
        descriptor.Field(d => d.ProviderMessageId).Description("The provider's id for the message (SES MessageId).");
    }
}

public sealed class NotificationPageObjectType : ObjectType<PagedResult<NotificationDto>>
{
    protected override void Configure(IObjectTypeDescriptor<PagedResult<NotificationDto>> descriptor)
    {
        descriptor.Name("NotificationPage");
        descriptor.Ignore(p => p.Map<object>(default!));
    }
}

/// <summary>GraphQL <c>NotificationTemplate</c>: a federation entity keyed by <c>id</c>.</summary>
public sealed class NotificationTemplateObjectType : ObjectType<NotificationTemplateDto>
{
    protected override void Configure(IObjectTypeDescriptor<NotificationTemplateDto> descriptor)
    {
        descriptor.Name("NotificationTemplate");
        descriptor.Description("One immutable version of a message template. Placeholders are written {{Name}}.");
        descriptor.Authorize(Policies.ViewTemplates);
        descriptor.Key("id").ResolveReferenceWith(_ => ResolveReferenceAsync(default, default!, default));
        descriptor.Field(t => t.IsPlatformDefault).Description("A platform default, used by tenants without their own active version. Read-only.");
        descriptor.Field(t => t.Variables).Description("The placeholders the subject and body use.");
        descriptor.Field(t => t.BodyTemplate).Description("HTML for email (values are HTML-encoded when rendered), plain text otherwise.");
    }

    private static Task<NotificationTemplateDto?> ResolveReferenceAsync(Guid id, [Service] ISender sender, CancellationToken cancellationToken) =>
        sender.Send(new GetNotificationTemplateQuery(id), cancellationToken);
}

public sealed class NotificationTemplatePageObjectType : ObjectType<PagedResult<NotificationTemplateDto>>
{
    protected override void Configure(IObjectTypeDescriptor<PagedResult<NotificationTemplateDto>> descriptor)
    {
        descriptor.Name("NotificationTemplatePage");
        descriptor.Ignore(p => p.Map<object>(default!));
    }
}

public sealed class NotificationPreferenceObjectType : ObjectType<NotificationPreferenceDto>
{
    protected override void Configure(IObjectTypeDescriptor<NotificationPreferenceDto> descriptor)
    {
        descriptor.Name("NotificationPreference");
        descriptor.Field(p => p.NotificationType).Description("A notification type, or * for every type on the channel.");
    }
}

public sealed class NotificationRecipientObjectType : ObjectType<NotificationRecipientDto>
{
    protected override void Configure(IObjectTypeDescriptor<NotificationRecipientDto> descriptor)
    {
        descriptor.Name("NotificationRecipient");
        descriptor.Description("Where a customer or user receives notifications. The push token itself is never returned.");
    }
}

public sealed class NotificationStatisticsObjectType : ObjectType<NotificationStatisticsDto>
{
    protected override void Configure(IObjectTypeDescriptor<NotificationStatisticsDto> descriptor)
    {
        descriptor.Name("NotificationStatistics");
        descriptor.Field(s => s.SuccessRate).Description("(SENT + DELIVERED) / (SENT + DELIVERED + FAILED) over the period; null when none finished.");
    }
}

public sealed class NotificationStatusCountObjectType : ObjectType<NotificationStatusCountDto>
{
    protected override void Configure(IObjectTypeDescriptor<NotificationStatusCountDto> descriptor) => descriptor.Name("NotificationStatusCount");
}

public sealed class NotificationChannelCountObjectType : ObjectType<NotificationChannelCountDto>
{
    protected override void Configure(IObjectTypeDescriptor<NotificationChannelCountDto> descriptor) => descriptor.Name("NotificationChannelCount");
}

public sealed class NotificationTypeCountObjectType : ObjectType<NotificationTypeCountDto>
{
    protected override void Configure(IObjectTypeDescriptor<NotificationTypeCountDto> descriptor) => descriptor.Name("NotificationTypeCount");
}

/// <summary>
/// Customer is owned by the customer subgraph; this subgraph contributes <c>Customer.notifications</c>, so a client can ask the
/// gateway for a customer together with the messages sent to it.
/// </summary>
public sealed record CustomerReference(Guid Id);

public sealed class CustomerReferenceObjectType : ObjectType<CustomerReference>
{
    public const int MaxNotifications = 100;

    protected override void Configure(IObjectTypeDescriptor<CustomerReference> descriptor)
    {
        descriptor.Name("Customer");
        descriptor.Key("id").ResolveReferenceWith(_ => Resolve(default));
        descriptor.Field("notifications")
            .Argument("first", a => a.Type<NonNullType<IntType>>().DefaultValue(20))
            .Type<NonNullType<ListType<NonNullType<NotificationObjectType>>>>()
            .Authorize(Policies.ViewNotifications)
            .Resolve(async ctx => (await ctx.Service<ISender>().Send(
                new GetNotificationsQuery(new NotificationFilter(RecipientId: ctx.Parent<CustomerReference>().Id), 1,
                    Math.Clamp(ctx.ArgumentValue<int>("first"), 1, MaxNotifications)),
                ctx.RequestAborted)).Items)
            .Description("Notifications sent to this customer, newest first (at most 100).");
    }

    private static CustomerReference Resolve(Guid id) => new(id);
}

public sealed class NotificationChannelEnumType : EnumType<NotificationChannel>
{
    protected override void Configure(IEnumTypeDescriptor<NotificationChannel> descriptor) => descriptor.Name("NotificationChannel");
}

public sealed class NotificationStatusEnumType : EnumType<NotificationStatus>
{
    protected override void Configure(IEnumTypeDescriptor<NotificationStatus> descriptor) => descriptor.Name("NotificationStatus");
}

public sealed class NotificationCategoryEnumType : EnumType<NotificationCategory>
{
    protected override void Configure(IEnumTypeDescriptor<NotificationCategory> descriptor) => descriptor.Name("NotificationCategory");
}

public sealed class NotificationDeliveryStatusEnumType : EnumType<DeliveryAttemptStatus>
{
    protected override void Configure(IEnumTypeDescriptor<DeliveryAttemptStatus> descriptor) => descriptor.Name("NotificationDeliveryStatus");
}

public sealed class NotificationTemplateStatusEnumType : EnumType<TemplateStatus>
{
    protected override void Configure(IEnumTypeDescriptor<TemplateStatus> descriptor) => descriptor.Name("NotificationTemplateStatus");
}
