using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using NotificationService.Application.Common.Interfaces;
using NotificationService.Domain.Notifications;
using NotificationService.Infrastructure.Messaging;
using NotificationService.Infrastructure.Persistence;
using Testcontainers.PostgreSql;

namespace NotificationService.IntegrationTests.Api;

/// <summary>
/// The real API (GraphQL, authorization, EF Core, inbox, delivery worker) against a throwaway Postgres container. A fake provider
/// stands in for SES and SNS. Background loops are off: tests feed events to the processor and run delivery rounds directly.
/// </summary>
public sealed class NotificationApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public static readonly Guid DefaultTenant = Guid.Parse("00000000-0000-0000-0000-00000000d001");

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:16-alpine").Build();

    public TestClock Clock { get; } = new();

    public FakeProviders Providers { get; } = new();

    public Task InitializeAsync() => _postgres.StartAsync();

    public new Task DisposeAsync() => _postgres.DisposeAsync().AsTask();

    internal GraphQLClient Admin(Guid? tenantId = null) => new(CreateClient(), tenantId, null, Guid.NewGuid(), "notification:read,notification:manage");

    internal GraphQLClient InternalService(Guid? tenantId = null) => new(CreateClient(), tenantId, null, Guid.NewGuid(), "notification:send,notification:read");

    internal GraphQLClient Customer(Guid customerId) =>
        new(CreateClient(), null, customerId, customerId, "notification:read,notification:preference");

    public AsyncServiceScope Scope(Guid? tenantId = null)
    {
        var scope = Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ITenantScope>().Use(tenantId ?? DefaultTenant);
        return scope;
    }

    public static NotificationDbContext Db(AsyncServiceScope scope) => scope.ServiceProvider.GetRequiredService<NotificationDbContext>();

    public IntegrationEventProcessor Processor => Services.GetRequiredService<IntegrationEventProcessor>();

    /// <summary>Runs delivery rounds until nothing due is left (as the background worker would).</summary>
    public async Task DeliverDueAsync()
    {
        var worker = Services.GetServices<IHostedService>().OfType<NotificationDeliveryWorker>().Single();
        while (await worker.RunOnceAsync(CancellationToken.None) > 0)
        {
        }
    }

    /// <summary>Publishes an event as a producer would (platform envelope), straight to the inbox processor.</summary>
    public Task<ProcessingOutcome> PublishAsync(
        string eventType, string source, object data, Guid? tenantId = null, Guid? eventId = null, bool withoutTenant = false) =>
        Processor.ProcessAsync(JsonSerializer.Serialize(new
        {
            eventId = eventId ?? Guid.NewGuid(),
            eventType,
            schemaVersion = 1,
            occurredAt = Clock.UtcNow,
            source,
            tenantId = withoutTenant ? (Guid?)null : tenantId ?? DefaultTenant,
            correlationId = "corr-" + Guid.NewGuid().ToString("N")[..8],
            data,
        }), CancellationToken.None);

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:NotificationDb", _postgres.GetConnectionString());
        builder.UseSetting("Database:ApplyMigrationsOnStartup", "true");
        builder.UseSetting("Auth:Disabled", "true");
        builder.UseSetting("Messaging:Sqs:Enabled", "false");
        builder.UseSetting("Messaging:Sqs:QueueUrl", "");
        builder.UseSetting("Messaging:Delivery:Enabled", "false");
        builder.UseSetting("Notifications:Retry:JitterRatio", "0");

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IDateTimeProvider>();
            services.AddSingleton<IDateTimeProvider>(Clock);
            services.RemoveAll<INotificationProviderFactory>();
            services.AddSingleton<INotificationProviderFactory>(Providers);
        });
    }
}

public sealed class TestClock : IDateTimeProvider
{
    private DateTime _now = new(2027, 3, 1, 8, 0, 0, DateTimeKind.Utc);

    public DateTime UtcNow => _now;

    public void Advance(TimeSpan by) => _now += by;
}

/// <summary>
/// Records every message and answers per address: queue outcomes with <see cref="Answer"/>; anything else is accepted.
/// Answers are keyed by address so tests sharing the database cannot consume each other's.
/// </summary>
public sealed class FakeProviders : INotificationProviderFactory
{
    private readonly ConcurrentDictionary<string, ConcurrentQueue<DeliveryOutcome>> _answers = new(StringComparer.OrdinalIgnoreCase);

    public ConcurrentBag<NotificationMessage> Sent { get; } = [];

    public void Answer(string address, params DeliveryOutcome[] outcomes)
    {
        var queue = _answers.GetOrAdd(address, _ => new ConcurrentQueue<DeliveryOutcome>());
        foreach (var outcome in outcomes)
        {
            queue.Enqueue(outcome);
        }
    }

    public IReadOnlyList<NotificationMessage> To(string address) =>
        Sent.Where(m => string.Equals(m.RecipientAddress, address, StringComparison.OrdinalIgnoreCase)).ToList();

    public INotificationProvider For(NotificationChannel channel) => new Provider(channel, this);

    private sealed class Provider(NotificationChannel channel, FakeProviders owner) : INotificationProvider
    {
        public NotificationChannel Channel => channel;

        public string Name => "fake";

        public Task<DeliveryOutcome> SendAsync(NotificationMessage message, CancellationToken cancellationToken)
        {
            owner.Sent.Add(message);
            return Task.FromResult(owner._answers.TryGetValue(message.RecipientAddress, out var queue) && queue.TryDequeue(out var answer)
                ? answer
                : DeliveryOutcome.Accepted($"fake-{Guid.NewGuid():N}"));
        }
    }
}

[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<NotificationApiFactory>
{
    public const string Name = "api";
}
