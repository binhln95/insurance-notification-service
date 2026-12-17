using System.Net;
using Amazon.Runtime;
using NotificationService.Domain.Notifications;

namespace NotificationService.Infrastructure.Providers;

/// <summary>Business document 4.3: transient failures are retried, permanent ones are not.</summary>
internal static class AwsErrors
{
    private static readonly HashSet<string> TransientCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        "Throttling", "ThrottlingException", "Throttled", "ThrottledException", "TooManyRequestsException", "RequestLimitExceeded",
        "ServiceUnavailable", "InternalFailure", "InternalError", "KMSThrottlingException", "AccountSendingPausedException",
        "ConfigurationSetSendingPausedException", "LimitExceeded", "LimitExceededException",
    };

    /// <param name="prefix">Error code prefix, e.g. <c>ses</c>.</param>
    public static DeliveryOutcome Classify(Exception exception, string prefix) => exception switch
    {
        AmazonServiceException { ErrorCode: { } code } ex when TransientCodes.Contains(code) =>
            DeliveryOutcome.Transient($"{prefix}.{Code(code)}", ex.Message),
        AmazonServiceException { StatusCode: HttpStatusCode.TooManyRequests } ex =>
            DeliveryOutcome.Transient($"{prefix}.throttled", ex.Message),
        AmazonServiceException { StatusCode: >= HttpStatusCode.InternalServerError } ex =>
            DeliveryOutcome.Transient($"{prefix}.unavailable", ex.Message),
        // Any other answer from the service is about the request itself (invalid address, rejected content, unverified sender).
        AmazonServiceException ex =>
            DeliveryOutcome.Permanent($"{prefix}.{Code(string.IsNullOrEmpty(ex.ErrorCode) ? ex.GetType().Name : ex.ErrorCode)}", ex.Message),
        // No answer: network error, DNS, timeout. Worth trying again.
        AmazonClientException or HttpRequestException or TimeoutException or TaskCanceledException =>
            DeliveryOutcome.Transient($"{prefix}.unreachable", exception.Message),
        _ => DeliveryOutcome.Transient($"{prefix}.error", exception.Message),
    };

    /// <summary><c>MessageRejected</c> → <c>message_rejected</c>.</summary>
    private static string Code(string errorCode)
    {
        var name = errorCode.EndsWith("Exception", StringComparison.Ordinal) ? errorCode[..^"Exception".Length] : errorCode;
        return string.Concat(name.Select((c, i) => i > 0 && char.IsUpper(c) ? "_" + char.ToLowerInvariant(c) : char.ToLowerInvariant(c).ToString()));
    }
}
