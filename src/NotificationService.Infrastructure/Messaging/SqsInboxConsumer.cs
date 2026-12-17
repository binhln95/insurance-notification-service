using Amazon.SQS;
using Amazon.SQS.Model;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace NotificationService.Infrastructure.Messaging;

/// <summary>
/// Long-polls the inbox queue and hands each message to <see cref="IntegrationEventProcessor"/>.
/// </summary>
/// <remarks>
/// A message is deleted once processed (or recognised as a duplicate or business-rejected). On a technical failure it is left on
/// the queue and made visible again after an exponential backoff; after the queue's <c>maxReceiveCount</c> SQS moves it to the
/// dead-letter queue (poison messages, business document 6.4).
/// </remarks>
internal sealed class SqsInboxConsumer(
    IAmazonSQS sqs,
    IntegrationEventProcessor processor,
    IOptions<MessagingOptions> options,
    ILogger<SqsInboxConsumer> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value.Sqs;
        if (!settings.Enabled || string.IsNullOrWhiteSpace(settings.QueueUrl))
        {
            logger.LogInformation("SQS consumer not started (Messaging:Sqs:QueueUrl not set or Enabled = false).");
            return;
        }

        logger.LogInformation("SQS consumer listening on {QueueUrl}.", settings.QueueUrl);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var response = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
                {
                    QueueUrl = settings.QueueUrl,
                    MaxNumberOfMessages = Math.Clamp(settings.MaxMessages, 1, 10),
                    WaitTimeSeconds = Math.Clamp(settings.WaitTimeSeconds, 0, 20),
                    MessageSystemAttributeNames = ["ApproximateReceiveCount"],
                }, stoppingToken);

                foreach (var message in response.Messages ?? [])
                {
                    await HandleAsync(message, settings, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Receiving from SQS failed; retrying in 5s.");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken).ContinueWith(_ => { }, CancellationToken.None);
            }
        }
    }

    private async Task HandleAsync(Message message, SqsOptions settings, CancellationToken cancellationToken)
    {
        try
        {
            await processor.ProcessAsync(message.Body, cancellationToken);
            await sqs.DeleteMessageAsync(settings.QueueUrl, message.ReceiptHandle, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            var receiveCount = message.Attributes is not null
                && message.Attributes.TryGetValue("ApproximateReceiveCount", out var count)
                && int.TryParse(count, out var parsed)
                    ? parsed
                    : 1;
            var delay = (int)Math.Min(settings.MaxBackoffSeconds, settings.BaseBackoffSeconds * Math.Pow(2, receiveCount - 1));

            logger.LogWarning(ex, "Message {MessageId} failed (receive {ReceiveCount}); retrying in {Delay}s.", message.MessageId, receiveCount, delay);
            try
            {
                await sqs.ChangeMessageVisibilityAsync(settings.QueueUrl, message.ReceiptHandle, delay, cancellationToken);
            }
            catch (Exception visibilityError)
            {
                logger.LogWarning(visibilityError, "Could not delay message {MessageId}; it returns after the queue's visibility timeout.", message.MessageId);
            }
        }
    }
}
