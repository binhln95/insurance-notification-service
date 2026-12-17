using Amazon;
using Amazon.Runtime;

namespace NotificationService.Infrastructure.Messaging;

/// <summary>The <c>Messaging</c> configuration section.</summary>
public sealed class MessagingOptions
{
    public const string SectionName = "Messaging";

    public AwsOptions Aws { get; set; } = new();

    public SqsOptions Sqs { get; set; } = new();

    public DeliveryWorkerOptions Delivery { get; set; } = new();
}

public sealed class AwsOptions
{
    /// <summary>AWS region, e.g. ap-southeast-1. Default: the SDK's own resolution (AWS_REGION...).</summary>
    public string? Region { get; set; }

    /// <summary>Endpoint override for every AWS client, e.g. LocalStack's <c>http://localstack:4566</c>. Not set on AWS.</summary>
    public string? ServiceUrl { get; set; }

    internal void Apply(ClientConfig config)
    {
        if (!string.IsNullOrWhiteSpace(ServiceUrl))
        {
            config.ServiceURL = ServiceUrl;
            config.AuthenticationRegion = Region ?? "us-east-1";
        }
        else if (!string.IsNullOrWhiteSpace(Region))
        {
            config.RegionEndpoint = RegionEndpoint.GetBySystemName(Region);
        }
    }
}

public sealed class SqsOptions
{
    /// <summary>
    /// This service's inbox queue: subscribed to the producers' topics (filtered on the event types it maps) and to the SES
    /// feedback topic. Not set: no consumer runs.
    /// </summary>
    public string? QueueUrl { get; set; }

    public bool Enabled { get; set; } = true;

    /// <summary>Messages per receive call (1..10).</summary>
    public int MaxMessages { get; set; } = 10;

    /// <summary>Long-poll wait (0..20 s).</summary>
    public int WaitTimeSeconds { get; set; } = 20;

    /// <summary>First retry delay of a failed message; doubled on each further receive, up to <see cref="MaxBackoffSeconds"/>.</summary>
    public int BaseBackoffSeconds { get; set; } = 5;

    public int MaxBackoffSeconds { get; set; } = 300;
}

/// <summary>The background worker that sends due notifications.</summary>
public sealed class DeliveryWorkerOptions
{
    public bool Enabled { get; set; } = true;

    /// <summary>How often to look for due notifications when the last batch was not full.</summary>
    public int PollIntervalSeconds { get; set; } = 2;

    public int BatchSize { get; set; } = 20;

    /// <summary>Notifications sent at the same time.</summary>
    public int MaxParallelism { get; set; } = 4;

    /// <summary>
    /// How long a taken notification is reserved for this instance. One still Processing after that was abandoned (crash) and is
    /// taken again: delivery is at-least-once. Keep it well above the providers' timeout.
    /// </summary>
    public int LeaseSeconds { get; set; } = 120;
}
