using NotificationService.Domain.Notifications;

namespace NotificationService.Application;

/// <summary>
/// The <c>Notifications</c> configuration section: which events notify whom, and the delivery rules. Configuration rather than
/// code, so a new event or a second channel for an existing one needs no release.
/// </summary>
public sealed class NotificationOptions
{
    public const string SectionName = "Notifications";

    /// <summary>Template language when the recipient has none and the event names none.</summary>
    public string DefaultLanguage { get; set; } = "en";

    /// <summary>{{RecipientName}} when the recipient directory has no name.</summary>
    public string DefaultRecipientName { get; set; } = "Customer";

    /// <summary>Security messages that are sent even when the recipient turned the type off.</summary>
    public string[] MandatoryTypes { get; set; } = ["PasswordReset", "EmailVerification"];

    public RetryOptions Retry { get; set; } = new();

    /// <summary>
    /// Event type → notifications to create (business document 6.3), e.g.
    /// <c>"PaymentSucceeded": [{ "NotificationType": "PaymentConfirmation", "Sources": ["payment"] }]</c>.
    /// An event type not listed here is acknowledged and ignored.
    /// </summary>
    public Dictionary<string, List<EventMapping>> EventMappings { get; set; } = new(StringComparer.Ordinal);

    public RetryPolicy RetryPolicy() =>
        Retry.DelaysSeconds is { Length: > 0 } delays
            ? new RetryPolicy(delays.Select(s => TimeSpan.FromSeconds(s)).ToList(), Retry.JitterRatio)
            : Domain.Notifications.RetryPolicy.Default;
}

public sealed class RetryOptions
{
    /// <summary>Wait before each attempt, in seconds (business document 4.3): attempt 1 immediate, then 30 s, 2 min, 10 min, 30 min.</summary>
    public int[] DelaysSeconds { get; set; } = [0, 30, 120, 600, 1800];

    /// <summary>Each delay is spread by ± this ratio (exponential backoff with jitter).</summary>
    public double JitterRatio { get; set; } = 0.2;
}

/// <summary>One notification an event causes.</summary>
public sealed class EventMapping
{
    /// <summary>Business purpose, e.g. <c>PaymentConfirmation</c>.</summary>
    public string NotificationType { get; set; } = null!;

    /// <summary>Template code; default: <see cref="NotificationType"/>.</summary>
    public string? TemplateCode { get; set; }

    public NotificationChannel Channel { get; set; } = NotificationChannel.Email;

    /// <summary>1 (most urgent) to 9.</summary>
    public int Priority { get; set; } = 5;

    /// <summary>Field of the event's <c>data</c> that holds the recipient's id. Default: <c>customerId</c>.</summary>
    public string RecipientIdField { get; set; } = "customerId";

    /// <summary>
    /// Field of the event's <c>data</c> that holds the address itself (e.g. <c>customerEmail</c>), when the producer includes
    /// it. Otherwise the recipient directory is asked.
    /// </summary>
    public string? AddressField { get; set; }

    /// <summary>
    /// The producers allowed to cause it (the envelope's <c>source</c>), e.g. <c>["payment"]</c>. Empty: any. A
    /// PaymentSucceeded claiming to come from another service is rejected.
    /// </summary>
    public string[] Sources { get; set; } = [];

    public string TemplateCodeOrType => string.IsNullOrWhiteSpace(TemplateCode) ? NotificationType : TemplateCode;
}
