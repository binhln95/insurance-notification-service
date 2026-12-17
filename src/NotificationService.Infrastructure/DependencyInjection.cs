using Amazon.SimpleEmail;
using Amazon.SimpleNotificationService;
using Amazon.SQS;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NotificationService.Application.Common.Interfaces;
using NotificationService.Application.Notifications;
using NotificationService.Infrastructure.Messaging;
using NotificationService.Infrastructure.Persistence;
using NotificationService.Infrastructure.Persistence.Repositories;
using NotificationService.Infrastructure.Providers;
using NotificationService.Infrastructure.Services;

namespace NotificationService.Infrastructure;

public static class DependencyInjection
{
    public const string ConnectionStringName = "NotificationDb";

    /// <remarks>
    /// The host must also register <see cref="ITenantContext"/>, <see cref="ITenantScope"/> (one scoped instance for both) and
    /// <see cref="ICurrentUser"/>: the API reads them from the access token.
    /// </remarks>
    public static IServiceCollection AddInfrastructure(this IServiceCollection services)
    {
        services.AddSingleton<IDateTimeProvider, DateTimeProvider>();
        services.AddSingleton<IRandomSource, RandomSource>();
        services.AddScoped<ICorrelationContext, CorrelationContext>();
        services.AddMetrics();
        services.AddSingleton<NotificationMetrics>();
        services.AddSingleton<INotificationMetrics>(sp => sp.GetRequiredService<NotificationMetrics>());

        // Read when the DbContext is first created, so tests and hosts can override configuration after registration.
        services.AddDbContext<NotificationDbContext>((sp, options) =>
        {
            var connectionString = sp.GetRequiredService<IConfiguration>().GetConnectionString(ConnectionStringName)
                ?? throw new InvalidOperationException($"Connection string '{ConnectionStringName}' is not configured.");
            options.UseNotificationDatabase(connectionString);
        });

        services.AddScoped<IUnitOfWork>(sp => sp.GetRequiredService<NotificationDbContext>());
        services.AddScoped<INotificationStatisticsReader, NotificationStatisticsReader>();

        // One generic repository for every aggregate root.
        services.AddScoped(typeof(IRepository<,>), typeof(Repository<,>));
        services.AddScoped(typeof(IReadRepository<,>), typeof(Repository<,>));

        services.AddOptions<MessagingOptions>().BindConfiguration(MessagingOptions.SectionName);
        AddAwsClients(services);
        AddProviders(services);

        services.AddSingleton<IntegrationEventProcessor>();
        services.AddHostedService<SqsInboxConsumer>();
        services.AddHostedService<NotificationDeliveryWorker>();
        return services;
    }

    /// <summary>Npgsql + snake_case naming, shared by the app, design-time tooling and tests.</summary>
    public static DbContextOptionsBuilder UseNotificationDatabase(this DbContextOptionsBuilder options, string connectionString) =>
        options
            .UseNpgsql(connectionString, npgsql => npgsql
                .MigrationsHistoryTable("__ef_migrations_history", NotificationDbContext.Schema)
                .UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery))
            .UseSnakeCaseNamingConvention();

    /// <summary>
    /// SQS, SNS and SES clients. Credentials come from the SDK's default chain: the ECS task role on AWS, environment variables
    /// locally (LocalStack ignores their values).
    /// </summary>
    private static void AddAwsClients(IServiceCollection services)
    {
        services.AddSingleton<IAmazonSQS>(sp => new AmazonSQSClient(Configure<AmazonSQSConfig>(sp)));
        services.AddSingleton<IAmazonSimpleNotificationService>(sp =>
            new AmazonSimpleNotificationServiceClient(Configure<AmazonSimpleNotificationServiceConfig>(sp)));
        services.AddSingleton<IAmazonSimpleEmailService>(sp => new AmazonSimpleEmailServiceClient(Configure<AmazonSimpleEmailServiceConfig>(sp)));
    }

    private static T Configure<T>(IServiceProvider sp)
        where T : Amazon.Runtime.ClientConfig, new()
    {
        var config = new T();
        sp.GetRequiredService<IOptions<MessagingOptions>>().Value.Aws.Apply(config);
        return config;
    }

    private static void AddProviders(IServiceCollection services)
    {
        services.AddOptions<ProviderOptions>().BindConfiguration(ProviderOptions.SectionName);
        services.AddSingleton<SesEmailProvider>();
        services.AddSingleton<SnsSmsProvider>();
        services.AddSingleton<INotificationProviderFactory, NotificationProviderFactory>();
    }
}
