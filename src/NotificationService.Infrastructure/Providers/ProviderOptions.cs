namespace NotificationService.Infrastructure.Providers;

/// <summary>
/// The <c>Providers</c> configuration section: which vendor delivers each channel (business document 7.3). <c>development</c>
/// logs the message and reports it delivered (local runs, tests); <c>none</c> leaves the channel without a provider, so its
/// notifications fail permanently with <c>provider.not_configured</c>.
/// </summary>
public sealed class ProviderOptions
{
    public const string SectionName = "Providers";

    public EmailProviderOptions Email { get; set; } = new();

    public SmsProviderOptions Sms { get; set; } = new();

    public PushProviderOptions Push { get; set; } = new();
}

public sealed class EmailProviderOptions
{
    /// <summary><c>ses</c>, <c>development</c> or <c>none</c>.</summary>
    public string Provider { get; set; } = "development";

    /// <summary>Sender address; with SES it must be a verified identity (an address, or one on a verified domain).</summary>
    public string FromAddress { get; set; } = "no-reply@insurance.local";

    public string? FromName { get; set; } = "Insurance Platform";

    /// <summary>SES configuration set whose event destination reports deliveries, bounces and complaints back to this service.</summary>
    public string? ConfigurationSetName { get; set; }

    public int TimeoutSeconds { get; set; } = 15;
}

public sealed class SmsProviderOptions
{
    /// <summary><c>sns</c> (Amazon SNS direct SMS), <c>development</c> or <c>none</c>.</summary>
    public string Provider { get; set; } = "development";

    /// <summary>Alphanumeric sender id, where the destination country supports it.</summary>
    public string? SenderId { get; set; }

    public int TimeoutSeconds { get; set; } = 15;
}

public sealed class PushProviderOptions
{
    /// <summary>
    /// <c>development</c> or <c>none</c>. Push is designed in (channel, templates, preferences) but has no vendor yet: plug in
    /// a Firebase Cloud Messaging <see cref="Application.Common.Interfaces.INotificationProvider"/> here when the mobile app exists.
    /// </summary>
    public string Provider { get; set; } = "none";
}
