using System.Net;
using System.Text.Json;
using Amazon.Runtime;
using Amazon.SimpleEmail.Model;
using FluentAssertions;
using NotificationService.Domain.Notifications;
using NotificationService.Infrastructure.Messaging;
using NotificationService.Infrastructure.Providers;

namespace NotificationService.UnitTests.Infrastructure;

public class IncomingMessageTests
{
    private const string Envelope = """
        { "eventId": "0193f0a0-0000-7000-8000-000000000001", "eventType": "ClaimDocumentsRequested", "schemaVersion": 1,
          "occurredAt": "2027-03-01T10:00:00Z", "source": "claims", "tenantId": "00000000-0000-0000-0000-00000000d001",
          "correlationId": "corr-1",
          "data": { "claimNumber": "CLM-2027-000042", "approvedAmount": 7500.00, "documentTypes": ["POLICE_REPORT", "PHOTOS"],
                    "payee": { "bank": "DBS" }, "reasonCode": null } }
        """;

    [Fact]
    public void Reads_the_platform_envelope_and_flattens_its_data()
    {
        var e = IncomingMessage.Parse(Envelope).Should().BeOfType<IncomingEvent>().Subject;

        e.EventType.Should().Be("ClaimDocumentsRequested");
        e.Source.Should().Be("claims");
        e.TenantId.Should().Be(Guid.Parse("00000000-0000-0000-0000-00000000d001"));
        e.OccurredAt.Should().Be(new DateTime(2027, 3, 1, 10, 0, 0, DateTimeKind.Utc));
        e.Data["claimNumber"].Should().Be("CLM-2027-000042");
        e.Data["approvedAmount"].Should().Be("7500.00", "amounts keep the producer's written form");
        e.Data["documentTypes"].Should().Be("POLICE_REPORT, PHOTOS");
        e.Data["payee.bank"].Should().Be("DBS");
        e.Data["reasonCode"].Should().BeNull();
    }

    [Fact]
    public void Unwraps_an_sns_notification()
    {
        var wrapped = JsonSerializer.Serialize(new { Type = "Notification", Message = Envelope });

        IncomingMessage.Parse(wrapped).Should().BeOfType<IncomingEvent>().Which.EventType.Should().Be("ClaimDocumentsRequested");
    }

    [Fact]
    public void Reads_the_business_document_example_with_a_payload()
    {
        const string body = """
            { "eventId": "0193f0a0-0000-7000-8000-000000000002", "eventType": "PaymentSucceeded", "schemaVersion": 1,
              "occurredAt": "2026-12-17T10:00:00Z", "correlationId": "correlation-123",
              "payload": { "customerEmail": "customer@example.com", "amount": 100.00, "currency": "USD" } }
            """;

        var e = (IncomingEvent)IncomingMessage.Parse(body);

        e.Data["customerEmail"].Should().Be("customer@example.com");
        e.TenantId.Should().BeNull();
    }

    [Fact]
    public void Reads_ses_bounce_and_delivery_records()
    {
        const string bounce = """
            { "eventType": "Bounce", "mail": { "messageId": "ses-1" },
              "bounce": { "bounceType": "Permanent", "bounceSubType": "General", "timestamp": "2027-03-01T10:05:00.000Z" } }
            """;
        var b = IncomingMessage.Parse(bounce).Should().BeOfType<SesFeedback>().Subject;
        b.Feedback.Should().Be(DeliveryFeedback.Bounced);
        b.Code.Should().Be("ses.bounce.permanent");
        b.At.Should().Be(new DateTime(2027, 3, 1, 10, 5, 0, DateTimeKind.Utc));
        b.InboxKey.Should().Be("ses:ses-1:Bounce");

        const string soft = """{ "eventType": "Bounce", "mail": { "messageId": "ses-2" }, "bounce": { "bounceType": "Transient" } }""";
        ((SesFeedback)IncomingMessage.Parse(soft)).Feedback.Should().BeNull("SES retries soft bounces itself");

        const string delivery = """{ "notificationType": "Delivery", "mail": { "messageId": "ses-3" }, "delivery": { "timestamp": "2027-03-01T10:06:00Z" } }""";
        ((SesFeedback)IncomingMessage.Parse(delivery)).Feedback.Should().Be(DeliveryFeedback.Delivered);
    }

    [Theory]
    [InlineData("""{ "eventType": "X" }""")]
    [InlineData("""{ "eventId": "not-a-uuid", "eventType": "X" }""")]
    [InlineData("[1, 2]")]
    public void Refuses_what_is_not_an_event(string body)
    {
        var parse = () => IncomingMessage.Parse(body);
        parse.Should().Throw<JsonException>();
    }
}

public class AwsErrorsTests
{
    [Fact]
    public void A_rejected_message_is_permanent() =>
        AwsErrors.Classify(new MessageRejectedException("Email address is not verified."), "ses")
            .Should().Be(DeliveryOutcome.Permanent("ses.message_rejected", "Email address is not verified."));

    [Fact]
    public void Throttling_and_outages_are_transient()
    {
        AwsErrors.Classify(new AmazonServiceException("slow down") { ErrorCode = "Throttling" }, "ses").Status
            .Should().Be(DeliveryAttemptStatus.TransientFailure);
        AwsErrors.Classify(new AmazonServiceException("boom") { StatusCode = HttpStatusCode.ServiceUnavailable }, "ses").Status
            .Should().Be(DeliveryAttemptStatus.TransientFailure);
        AwsErrors.Classify(new HttpRequestException("connection refused"), "ses").ErrorCode.Should().Be("ses.unreachable");
    }

    [Fact]
    public void Plain_text_part_drops_markup() =>
        SesEmailProvider.PlainText("<h2>Hello Jane,</h2>\n<p>Paid &amp; done.</p><p>Bye</p>").Should().Be("Hello Jane,\n\nPaid & done.\nBye");
}
