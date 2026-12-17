using System.Net;
using System.Text.RegularExpressions;
using Amazon.SimpleEmail;
using Amazon.SimpleEmail.Model;
using Amazon.SimpleNotificationService;
using Amazon.SimpleNotificationService.Model;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NotificationService.Application.Common.Interfaces;
using NotificationService.Domain.Notifications;
using SnsMessageAttribute = Amazon.SimpleNotificationService.Model.MessageAttributeValue;

namespace NotificationService.Infrastructure.Providers;

/// <summary>Email through Amazon SES (business document 7.3, the first provider to implement).</summary>
internal sealed partial class SesEmailProvider(IAmazonSimpleEmailService ses, IOptions<ProviderOptions> options, ILogger<SesEmailProvider> logger)
    : INotificationProvider
{
    public NotificationChannel Channel => NotificationChannel.Email;

    public string Name => "ses";

    public async Task<DeliveryOutcome> SendAsync(NotificationMessage message, CancellationToken cancellationToken)
    {
        var settings = options.Value.Email;
        var request = new SendEmailRequest
        {
            Source = string.IsNullOrWhiteSpace(settings.FromName) ? settings.FromAddress : $"\"{settings.FromName}\" <{settings.FromAddress}>",
            Destination = new Destination { ToAddresses = [message.RecipientAddress] },
            Message = new Message
            {
                Subject = new Content { Charset = "UTF-8", Data = message.Subject ?? message.NotificationType },
                Body = new Body
                {
                    Html = new Content { Charset = "UTF-8", Data = message.Body },
                    Text = new Content { Charset = "UTF-8", Data = PlainText(message.Body) },
                },
            },
            ConfigurationSetName = string.IsNullOrWhiteSpace(settings.ConfigurationSetName) ? null : settings.ConfigurationSetName,
            // Shown in SES event records: which notification a bounce belongs to, without a database lookup.
            Tags =
            [
                new MessageTag { Name = "notification_id", Value = message.NotificationId.ToString() },
                new MessageTag { Name = "notification_type", Value = TagValue(message.NotificationType) },
            ],
        };

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, settings.TimeoutSeconds)));
        try
        {
            var response = await ses.SendEmailAsync(request, timeout.Token);
            return DeliveryOutcome.Accepted(response.MessageId);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            var outcome = AwsErrors.Classify(ex, "ses");
            logger.LogWarning("SES refused notification {NotificationId}: {Code} {Message}", message.NotificationId, outcome.ErrorCode, ex.Message);
            return outcome;
        }
    }

    /// <summary>Text part for clients that do not show HTML: tags removed, entities decoded.</summary>
    internal static string PlainText(string html)
    {
        var withBreaks = BlockEnd().Replace(html, "\n");
        var text = WebUtility.HtmlDecode(Tag().Replace(withBreaks, string.Empty));
        return BlankLines().Replace(text, "\n\n").Trim();
    }

    private static string TagValue(string value) => Regex.Replace(value, "[^A-Za-z0-9_-]", "_");

    [GeneratedRegex(@"</(p|h[1-6]|div|li|tr)>|<br\s*/?>", RegexOptions.IgnoreCase)]
    private static partial Regex BlockEnd();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex Tag();

    [GeneratedRegex(@"\n\s*\n+")]
    private static partial Regex BlankLines();
}

/// <summary>Transactional SMS through Amazon SNS direct publish (business document 7.3: an AWS SMS provider).</summary>
internal sealed class SnsSmsProvider(IAmazonSimpleNotificationService sns, IOptions<ProviderOptions> options, ILogger<SnsSmsProvider> logger)
    : INotificationProvider
{
    public NotificationChannel Channel => NotificationChannel.Sms;

    public string Name => "sns-sms";

    public async Task<DeliveryOutcome> SendAsync(NotificationMessage message, CancellationToken cancellationToken)
    {
        var settings = options.Value.Sms;
        var attributes = new Dictionary<string, SnsMessageAttribute>
        {
            ["AWS.SNS.SMS.SMSType"] = new() { DataType = "String", StringValue = "Transactional" },
        };
        if (!string.IsNullOrWhiteSpace(settings.SenderId))
        {
            attributes["AWS.SNS.SMS.SenderID"] = new() { DataType = "String", StringValue = settings.SenderId };
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, settings.TimeoutSeconds)));
        try
        {
            var response = await sns.PublishAsync(new PublishRequest
            {
                PhoneNumber = message.RecipientAddress,
                Message = message.Body,
                MessageAttributes = attributes,
            }, timeout.Token);
            return DeliveryOutcome.Accepted(response.MessageId);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            var outcome = AwsErrors.Classify(ex, "sns");
            logger.LogWarning("SNS refused SMS notification {NotificationId}: {Code} {Message}", message.NotificationId, outcome.ErrorCode, ex.Message);
            return outcome;
        }
    }
}

/// <summary>
/// Local development and tests: writes the message to the log (address masked) and reports it delivered. Never configure it in
/// a deployed environment: nothing reaches the recipient.
/// </summary>
internal sealed class DevelopmentProvider(NotificationChannel channel, ILogger<DevelopmentProvider> logger) : INotificationProvider
{
    public NotificationChannel Channel => channel;

    public string Name => "development";

    public Task<DeliveryOutcome> SendAsync(NotificationMessage message, CancellationToken cancellationToken)
    {
        logger.LogInformation(
            "[development {Channel}] to {Recipient}: {Subject}\n{Body}",
            channel, RecipientAddress.Mask(message.RecipientAddress), message.Subject, message.Body);
        return Task.FromResult(DeliveryOutcome.Delivered($"dev-{Guid.NewGuid():N}"));
    }
}

/// <summary>Business document 7.2: resolves the provider of a channel from configuration.</summary>
internal sealed class NotificationProviderFactory : INotificationProviderFactory
{
    private readonly Dictionary<NotificationChannel, INotificationProvider> _providers = [];

    public NotificationProviderFactory(IServiceProvider services, IOptions<ProviderOptions> options)
    {
        var settings = options.Value;
        Register(services, NotificationChannel.Email, settings.Email.Provider, "ses", typeof(SesEmailProvider));
        Register(services, NotificationChannel.Sms, settings.Sms.Provider, "sns", typeof(SnsSmsProvider));
        Register(services, NotificationChannel.Push, settings.Push.Provider, vendor: null, vendorType: null);
    }

    public INotificationProvider? For(NotificationChannel channel) => _providers.GetValueOrDefault(channel);

    private void Register(IServiceProvider services, NotificationChannel channel, string? name, string? vendor, Type? vendorType)
    {
        var choice = (name ?? "none").Trim().ToLowerInvariant();
        if (choice == "development")
        {
            _providers[channel] = new DevelopmentProvider(channel, services.GetRequiredService<ILogger<DevelopmentProvider>>());
        }
        else if (vendor is not null && choice == vendor)
        {
            _providers[channel] = (INotificationProvider)services.GetRequiredService(vendorType!);
        }
        else if (choice != "none")
        {
            throw new InvalidOperationException($"Providers:{channel}:Provider '{name}' is not supported (use {vendor ?? "development"}, development or none).");
        }
    }
}
