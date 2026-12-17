using NotificationService.Api.GraphQL.Errors;
using NotificationService.Api.GraphQL.Types;

namespace NotificationService.Api.GraphQL;

public static class DependencyInjection
{
    public static IServiceCollection AddGraphQLApi(this IServiceCollection services, IHostEnvironment environment)
    {
        services
            .AddGraphQLServer()
            // Apollo Federation v2 subgraph: the gateway (insurance-graphql-gateway) composes it into the supergraph.
            .AddApolloFederation()
            .AddQueryType<Query>()
            .AddMutationType<Mutation>()
            .AddType<NotificationObjectType>()
            .AddType<NotificationDeliveryObjectType>()
            .AddType<NotificationPageObjectType>()
            .AddType<NotificationTemplateObjectType>()
            .AddType<NotificationTemplatePageObjectType>()
            .AddType<NotificationPreferenceObjectType>()
            .AddType<NotificationRecipientObjectType>()
            .AddType<NotificationStatisticsObjectType>()
            .AddType<NotificationStatusCountObjectType>()
            .AddType<NotificationChannelCountObjectType>()
            .AddType<NotificationTypeCountObjectType>()
            .AddType<CustomerReferenceObjectType>()
            .AddType<NotificationChannelEnumType>()
            .AddType<NotificationStatusEnumType>()
            .AddType<NotificationCategoryEnumType>()
            .AddType<NotificationDeliveryStatusEnumType>()
            .AddType<NotificationTemplateStatusEnumType>()
            .AddAuthorization()
            .AddErrorFilter<ApplicationErrorFilter>()
            .ModifyRequestOptions(options => options.IncludeExceptionDetails = environment.IsDevelopment());

        return services;
    }
}
