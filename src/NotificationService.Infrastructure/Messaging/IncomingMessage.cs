using System.Globalization;
using System.Text.Json;
using NotificationService.Application.Notifications;
using NotificationService.Domain.Notifications;

namespace NotificationService.Infrastructure.Messaging;

/// <summary>What arrives on the inbox queue: a platform event, or an SES delivery feedback record.</summary>
public abstract record IncomingMessage
{
    /// <summary>
    /// Reads an SQS message body: the payload itself (raw message delivery) or an SNS notification wrapping it.
    /// Throws <see cref="JsonException"/> on anything else (the message ends in the dead-letter queue).
    /// </summary>
    public static IncomingMessage Parse(string body)
    {
        using var document = JsonDocument.Parse(body);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("The message is not a JSON object.");
        }

        if (Get(root, "Type")?.GetString() == "Notification" && Get(root, "Message") is { ValueKind: JsonValueKind.String } message)
        {
            return Parse(message.GetString()!);
        }

        return Get(root, "mail") is { ValueKind: JsonValueKind.Object }
            ? SesFeedback.From(root)
            : IncomingEvent.From(root);
    }

    internal static JsonElement? Get(JsonElement element, string name)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return property.Value.ValueKind == JsonValueKind.Null ? null : property.Value;
            }
        }

        return null;
    }
}

/// <summary>
/// The platform's event envelope (same shape every producer publishes): <c>eventId</c>, <c>eventType</c>, <c>schemaVersion</c>,
/// <c>occurredAt</c>, <c>source</c>, <c>tenantId</c>, <c>correlationId</c>, <c>data</c>. A flat envelope with the fields at the top
/// level and the business fields under <c>payload</c> (business document 6.2's example) is read too.
/// </summary>
public sealed record IncomingEvent(Guid EventId, string EventType, string? Source, Guid? TenantId, DateTime OccurredAt, string? CorrelationId,
    IReadOnlyDictionary<string, string?> Data) : IncomingMessage
{
    internal static IncomingEvent From(JsonElement root)
    {
        var eventId = Get(root, "eventId") is { ValueKind: JsonValueKind.String } id && Guid.TryParse(id.GetString(), out var parsed)
            ? parsed
            : throw new JsonException("eventId is missing or not a UUID.");
        var eventType = Get(root, "eventType")?.GetString() ?? throw new JsonException("eventType is missing.");
        var tenant = Get(root, "tenantId") is { ValueKind: JsonValueKind.String } t && Guid.TryParse(t.GetString(), out var tenantId)
            ? tenantId
            : (Guid?)null;
        var occurredAt = Get(root, "occurredAt") is { ValueKind: JsonValueKind.String } o && o.TryGetDateTime(out var at)
            ? at.ToUniversalTime()
            : DateTime.UtcNow;
        var data = Get(root, "data") ?? Get(root, "payload");

        var fields = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        if (data is { ValueKind: JsonValueKind.Object } d)
        {
            Flatten(d, prefix: null, fields);
        }

        return new IncomingEvent(eventId, eventType, Get(root, "source")?.GetString(), tenant, occurredAt,
            Get(root, "correlationId")?.GetString(), fields);
    }

    public NotificationEvent ToNotificationEvent() => new(EventId, EventType, Source, TenantId, OccurredAt, CorrelationId, Data);

    /// <summary>
    /// <c>{ "a": { "b": 1 }, "list": ["X", "Y"] }</c> → <c>a.b = "1"</c>, <c>list = "X, Y"</c>. Numbers keep their written form
    /// (7500.00 stays 7500.00), so amounts render as the producer wrote them.
    /// </summary>
    internal static void Flatten(JsonElement element, string? prefix, IDictionary<string, string?> into)
    {
        foreach (var property in element.EnumerateObject())
        {
            var name = prefix is null ? property.Name : $"{prefix}.{property.Name}";
            var value = property.Value;
            switch (value.ValueKind)
            {
                case JsonValueKind.Object:
                    Flatten(value, name, into);
                    break;
                case JsonValueKind.Array:
                    into[name] = string.Join(", ", value.EnumerateArray().Select(Scalar).Where(s => s is not null));
                    break;
                default:
                    into[name] = Scalar(value);
                    break;
            }
        }
    }

    private static string? Scalar(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString(),
        JsonValueKind.Number => value.GetRawText(),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        JsonValueKind.Object or JsonValueKind.Array => value.GetRawText(),
        _ => null,
    };
}

/// <summary>
/// An Amazon SES event (configuration set event destination, or identity notification): what happened to a message SES
/// accepted. Matched to the notification by <see cref="MessageId"/> (the provider message id of its accepted attempt).
/// </summary>
public sealed record SesFeedback(string MessageId, string Kind, DeliveryFeedback? Feedback, DateTime At, string? Code, string? Detail)
    : IncomingMessage
{
    /// <summary>The inbox key: one record per message and kind.</summary>
    public string InboxKey => $"ses:{MessageId}:{Kind}";

    internal static SesFeedback From(JsonElement root)
    {
        var mail = Get(root, "mail")!.Value;
        var messageId = Get(mail, "messageId")?.GetString() ?? throw new JsonException("SES record without mail.messageId.");
        var kind = (Get(root, "eventType") ?? Get(root, "notificationType"))?.GetString() ?? "Unknown";

        return kind switch
        {
            "Delivery" => new SesFeedback(messageId, kind, DeliveryFeedback.Delivered, Time(Get(root, "delivery")), null, null),
            "Bounce" => Bounce(root, messageId, kind),
            "Complaint" => new SesFeedback(messageId, kind, DeliveryFeedback.Complained, Time(Get(root, "complaint")),
                "ses.complaint",
                Get(root, "complaint") is { ValueKind: JsonValueKind.Object } c ? Get(c, "complaintFeedbackType")?.GetString() : null),
            // Send, Reject, Open, Click, DeliveryDelay, RenderingFailure...: recorded, no status change.
            _ => new SesFeedback(messageId, kind, null, DateTime.UtcNow, null, null),
        };
    }

    private static SesFeedback Bounce(JsonElement root, string messageId, string kind)
    {
        var bounce = Get(root, "bounce");
        var type = bounce is { } b ? Get(b, "bounceType")?.GetString() : null;
        var subType = bounce is { } s ? Get(s, "bounceSubType")?.GetString() : null;
        // A transient (soft) bounce is retried by SES itself; only a permanent one fails the notification.
        return new SesFeedback(messageId, kind, type == "Permanent" ? DeliveryFeedback.Bounced : null, Time(bounce),
            $"ses.bounce.{(type ?? "unknown").ToLowerInvariant()}", $"{type} bounce ({subType}).");
    }

    private static DateTime Time(JsonElement? section) =>
        section is { ValueKind: JsonValueKind.Object } s && Get(s, "timestamp") is { ValueKind: JsonValueKind.String } t
        && DateTime.TryParse(t.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var at)
            ? at
            : DateTime.UtcNow;
}
