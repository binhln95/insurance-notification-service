using System.Text.Json;
using FluentAssertions;
using NotificationService.Domain.Notifications;
using NotificationService.Infrastructure.Messaging;

namespace NotificationService.IntegrationTests.Api;

/// <summary>End to end through the inbox processor, the delivery worker and the GraphQL API.</summary>
[Collection(ApiCollection.Name)]
public sealed class NotificationFlowTests(NotificationApiFactory factory)
{
    private const string Fields =
        "id notificationType channel status recipientId recipientAddress subject content templateId templateVersion sourceEventId " +
        "failureCode attemptCount nextAttemptAt deliveries { attemptNumber provider providerMessageId status errorCode }";

    private const string BySource =
        "query($s: String!) { getNotifications(filter: { sourceEventId: $s }) { totalCount items { " + Fields + " } } }";

    private static string Email() => $"jane.{Guid.NewGuid():N}@example.com";

    private async Task<Guid> RegisterAsync(string email, Guid? recipientId = null, Guid? tenantId = null)
    {
        var id = recipientId ?? Guid.NewGuid();
        await Ok(factory.Admin(tenantId).SendAsync(
            "mutation($i: UpsertNotificationRecipientInput!) { upsertNotificationRecipient(input: $i) { recipientId } }",
            new { i = new { recipientId = id, displayName = "Jane Tan", email } }), "upsertNotificationRecipient");
        return id;
    }

    private async Task<JsonElement> NotificationOfAsync(Guid eventId, Guid? tenantId = null)
    {
        var page = await Ok(factory.Admin(tenantId).SendAsync(BySource, new { s = eventId.ToString() }), "getNotifications");
        page.GetProperty("totalCount").GetInt32().Should().Be(1);
        return page.GetProperty("items")[0];
    }

    private static async Task<JsonElement> Ok(Task<GraphQLResult> call, string field)
    {
        var result = await call;
        result.HasErrors.Should().BeFalse(result.ToString());
        return result.Data(field);
    }

    private static string Status(JsonElement n) => n.GetProperty("status").GetString()!;

    private static object ClaimApproved(Guid customerId) => new
    {
        claimId = Guid.NewGuid(),
        claimNumber = "CLM-2027-000042",
        customerId,
        policyId = Guid.NewGuid(),
        approvedAmount = 7500.00m,
        currency = "SGD",
    };

    [Fact]
    public async Task An_event_is_rendered_from_the_platform_template_and_delivered_in_the_background()
    {
        var email = Email();
        var customer = await RegisterAsync(email);
        var eventId = Guid.NewGuid();

        (await factory.PublishAsync("ClaimApproved", "claims", ClaimApproved(customer), eventId: eventId)).Should().Be(ProcessingOutcome.Processed);

        var pending = await NotificationOfAsync(eventId);
        Status(pending).Should().Be("PENDING");
        pending.GetProperty("notificationType").GetString().Should().Be("ClaimApproved");
        pending.GetProperty("recipientAddress").GetString().Should().Be(email);
        pending.GetProperty("subject").GetString().Should().Be("Your claim CLM-2027-000042 has been approved");
        pending.GetProperty("content").GetString().Should().Contain("Hello Jane Tan").And.Contain("7500.00 SGD");
        pending.GetProperty("templateVersion").GetInt32().Should().BeGreaterThanOrEqualTo(1);
        factory.Providers.To(email).Should().BeEmpty("the event handler only creates the notification");

        await factory.DeliverDueAsync();

        var sent = await NotificationOfAsync(eventId);
        Status(sent).Should().Be("SENT");
        sent.GetProperty("deliveries").EnumerateArray().Should().ContainSingle()
            .Which.GetProperty("status").GetString().Should().Be("ACCEPTED");
        factory.Providers.To(email).Should().ContainSingle().Which.Subject.Should().Be("Your claim CLM-2027-000042 has been approved");
    }

    [Fact]
    public async Task A_redelivered_event_notifies_once()
    {
        var customer = await RegisterAsync(Email());
        var eventId = Guid.NewGuid();

        (await factory.PublishAsync("ClaimApproved", "claims", ClaimApproved(customer), eventId: eventId)).Should().Be(ProcessingOutcome.Processed);
        (await factory.PublishAsync("ClaimApproved", "claims", ClaimApproved(customer), eventId: eventId)).Should().Be(ProcessingOutcome.Duplicate);

        await NotificationOfAsync(eventId); // exactly one
    }

    [Fact]
    public async Task Events_without_tenant_or_from_the_wrong_producer_are_rejected_and_unknown_ones_ignored()
    {
        var customer = await RegisterAsync(Email());

        (await factory.PublishAsync("ClaimApproved", "claims", ClaimApproved(customer), withoutTenant: true)).Should().Be(ProcessingOutcome.Rejected);
        (await factory.PublishAsync("ClaimApproved", "payment", ClaimApproved(customer))).Should().Be(ProcessingOutcome.Rejected);
        (await factory.PublishAsync("ClaimAssessmentCompleted", "claims", new { claimId = Guid.NewGuid() })).Should().Be(ProcessingOutcome.Ignored);
    }

    [Fact]
    public async Task An_unknown_recipient_fails_and_is_delivered_after_registration_and_retry()
    {
        var customer = Guid.NewGuid();
        var eventId = Guid.NewGuid();
        await factory.PublishAsync("ClaimSubmitted", "claims",
            new { claimId = Guid.NewGuid(), claimNumber = "CLM-2027-000043", customerId = customer, claimedAmount = 1200.50m, currency = "SGD" },
            eventId: eventId);

        var failed = await NotificationOfAsync(eventId);
        Status(failed).Should().Be("FAILED");
        failed.GetProperty("failureCode").GetString().Should().Be("recipient.unresolved");
        failed.GetProperty("content").GetString().Should().Contain("CLM-2027-000043");

        var email = Email();
        await RegisterAsync(email, customer);
        var retried = await Ok(factory.Admin().SendAsync(
            "mutation($i: RetryNotificationInput!) { retryNotification(input: $i) { status recipientAddress } }",
            new { i = new { notificationId = failed.GetProperty("id").GetGuid() } }), "retryNotification");
        Status(retried).Should().Be("PENDING");
        retried.GetProperty("recipientAddress").GetString().Should().Be(email);

        await factory.DeliverDueAsync();
        Status(await NotificationOfAsync(eventId)).Should().Be("SENT");
    }

    [Fact]
    public async Task A_transient_failure_is_retried_after_the_policy_delay()
    {
        var email = Email();
        var customer = await RegisterAsync(email);
        factory.Providers.Answer(email, DeliveryOutcome.Transient("ses.throttled", "slow down"));
        var eventId = Guid.NewGuid();
        await factory.PublishAsync("PolicyIssued", "policy",
            new { policyId = Guid.NewGuid(), policyNumber = "POL-2027-000001", customerId = customer, effectiveDate = "2027-03-01", expirationDate = "2028-02-29" },
            eventId: eventId);

        await factory.DeliverDueAsync();
        var waiting = await NotificationOfAsync(eventId);
        Status(waiting).Should().Be("PENDING");
        waiting.GetProperty("attemptCount").GetInt32().Should().Be(1);
        waiting.GetProperty("failureCode").GetString().Should().Be("ses.throttled");
        waiting.GetProperty("nextAttemptAt").GetDateTimeOffset().Should().Be(new DateTimeOffset(factory.Clock.UtcNow.AddSeconds(30)));

        await factory.DeliverDueAsync();
        (await NotificationOfAsync(eventId)).GetProperty("attemptCount").GetInt32().Should().Be(1, "the retry is not due yet");

        factory.Clock.Advance(TimeSpan.FromSeconds(31));
        await factory.DeliverDueAsync();
        var sent = await NotificationOfAsync(eventId);
        Status(sent).Should().Be("SENT");
        sent.GetProperty("deliveries").EnumerateArray().Select(d => d.GetProperty("status").GetString())
            .Should().Equal("TRANSIENT_FAILURE", "ACCEPTED");
    }

    [Fact]
    public async Task A_permanent_failure_is_not_retried()
    {
        var email = Email();
        var customer = await RegisterAsync(email);
        factory.Providers.Answer(email, DeliveryOutcome.Permanent("ses.message_rejected", "Address blacklisted."));
        var eventId = Guid.NewGuid();
        await factory.PublishAsync("ClaimApproved", "claims", ClaimApproved(customer), eventId: eventId);

        await factory.DeliverDueAsync();
        factory.Clock.Advance(TimeSpan.FromHours(1));
        await factory.DeliverDueAsync();

        var failed = await NotificationOfAsync(eventId);
        Status(failed).Should().Be("FAILED");
        failed.GetProperty("failureCode").GetString().Should().Be("ses.message_rejected");
        failed.GetProperty("attemptCount").GetInt32().Should().Be(1);
    }

    [Fact]
    public async Task An_opted_out_recipient_is_not_notified_except_for_mandatory_security_messages()
    {
        var email = Email();
        var customer = await RegisterAsync(email);
        await Ok(factory.Customer(customer).SendAsync(
            "mutation($i: UpdateNotificationPreferenceInput!) { updateNotificationPreference(input: $i) { isEnabled } }",
            new { i = new { recipientId = customer, notificationType = "*", channel = "EMAIL", isEnabled = false } }), "updateNotificationPreference");

        var claimEvent = Guid.NewGuid();
        await factory.PublishAsync("ClaimApproved", "claims", ClaimApproved(customer), eventId: claimEvent);
        var suppressed = await NotificationOfAsync(claimEvent);
        Status(suppressed).Should().Be("CANCELLED");
        suppressed.GetProperty("failureCode").GetString().Should().Be("recipient.opted_out");

        var resetEvent = Guid.NewGuid();
        await factory.PublishAsync("PasswordResetRequested", "identity",
            new { userId = customer, email, resetUrl = "https://app.example.com/reset?token=abc" }, eventId: resetEvent);
        Status(await NotificationOfAsync(resetEvent)).Should().Be("PENDING");
    }

    [Fact]
    public async Task A_customer_cannot_change_another_customers_preferences()
    {
        var result = await factory.Customer(Guid.NewGuid()).SendAsync(
            "mutation($i: UpdateNotificationPreferenceInput!) { updateNotificationPreference(input: $i) { isEnabled } }",
            new { i = new { recipientId = Guid.NewGuid(), notificationType = "*", channel = "EMAIL", isEnabled = false } });

        result.ErrorCode.Should().Be("RECIPIENT_FORBIDDEN");
    }

    [Fact]
    public async Task A_tenant_overrides_a_platform_template_with_its_own_versions()
    {
        var tenant = Guid.NewGuid();
        var otherTenant = Guid.NewGuid();
        const string Templates = "query { getNotificationTemplates(filter: { code: \"ClaimRejected\" }) { items { id isPlatformDefault version status } } }";
        var platform = (await Ok(factory.Admin(tenant).SendAsync(Templates), "getNotificationTemplates")).GetProperty("items")
            .EnumerateArray().Single(t => t.GetProperty("isPlatformDefault").GetBoolean() && t.GetProperty("status").GetString() == "ACTIVE");

        const string Update =
            "mutation($i: UpdateNotificationTemplateInput!) { updateNotificationTemplate(input: $i) { id isPlatformDefault version status variables } }";
        var v1 = await Ok(factory.Admin(tenant).SendAsync(Update, new
        {
            i = new { templateId = platform.GetProperty("id").GetGuid(), subjectTemplate = "Claim {{ClaimNumber}}", bodyTemplate = "<p>Custom {{ClaimNumber}}</p>" },
        }), "updateNotificationTemplate");
        v1.GetProperty("isPlatformDefault").GetBoolean().Should().BeFalse();
        v1.GetProperty("version").GetInt32().Should().Be(1);
        Status(v1).Should().Be("ACTIVE");
        v1.GetProperty("variables").EnumerateArray().Select(v => v.GetString()).Should().Equal("ClaimNumber");

        var rejected = new { claimId = Guid.NewGuid(), claimNumber = "CLM-2027-000044", customerId = Guid.Empty, policyId = Guid.NewGuid() };
        var mine = Guid.NewGuid();
        await factory.PublishAsync("ClaimRejected", "claims", rejected with { customerId = await RegisterAsync(Email(), tenantId: tenant) },
            tenantId: tenant, eventId: mine);
        var theirs = Guid.NewGuid();
        await factory.PublishAsync("ClaimRejected", "claims", rejected with { customerId = await RegisterAsync(Email(), tenantId: otherTenant) },
            tenantId: otherTenant, eventId: theirs);

        var custom = await NotificationOfAsync(mine, tenant);
        custom.GetProperty("content").GetString().Should().Be("<p>Custom CLM-2027-000044</p>");
        custom.GetProperty("templateId").GetGuid().Should().Be(v1.GetProperty("id").GetGuid());
        (await NotificationOfAsync(theirs, otherTenant)).GetProperty("content").GetString().Should().Contain("unable to approve");

        var v2 = await Ok(factory.Admin(tenant).SendAsync(Update, new
        {
            i = new { templateId = v1.GetProperty("id").GetGuid(), subjectTemplate = "Claim {{ClaimNumber}}", bodyTemplate = "<p>v2 {{ClaimNumber}}</p>" },
        }), "updateNotificationTemplate");
        v2.GetProperty("version").GetInt32().Should().Be(2);
        var old = await Ok(factory.Admin(tenant).SendAsync(
            "query($id: UUID!) { getNotificationTemplate(id: $id) { status } }", new { id = v1.GetProperty("id").GetGuid() }), "getNotificationTemplate");
        Status(old).Should().Be("INACTIVE");

        var forbidden = await factory.Admin(tenant).SendAsync(
            "mutation($id: UUID!) { deactivateNotificationTemplate(templateId: $id) { status } }", new { id = platform.GetProperty("id").GetGuid() });
        forbidden.ErrorCode.Should().Be("TEMPLATE_PLATFORM_DEFAULT");
    }

    [Fact]
    public async Task SendNotification_is_template_based_idempotent_and_for_internal_services_only()
    {
        const string Send = "mutation($i: SendNotificationInput!) { sendNotification(input: $i) { id status failureCode subject } }";
        var key = Guid.NewGuid().ToString();
        var input = new
        {
            i = new
            {
                notificationType = "ClaimApproved",
                idempotencyKey = key,
                recipientAddress = Email(),
                variables = new[]
                {
                    new { name = "ClaimNumber", value = "CLM-1" }, new { name = "ApprovedAmount", value = "10.00" }, new { name = "Currency", value = "SGD" },
                },
            },
        };

        var first = await Ok(factory.InternalService().SendAsync(Send, input), "sendNotification");
        Status(first).Should().Be("PENDING");
        first.GetProperty("subject").GetString().Should().Be("Your claim CLM-1 has been approved");
        var again = await Ok(factory.InternalService().SendAsync(Send, input), "sendNotification");
        again.GetProperty("id").GetGuid().Should().Be(first.GetProperty("id").GetGuid());

        var missing = await Ok(factory.InternalService().SendAsync(Send, new
        {
            i = new { notificationType = "ClaimApproved", idempotencyKey = Guid.NewGuid().ToString(), recipientAddress = Email() },
        }), "sendNotification");
        Status(missing).Should().Be("FAILED");
        missing.GetProperty("failureCode").GetString().Should().Be("template.variable_missing");

        (await factory.Customer(Guid.NewGuid()).SendAsync(Send, input)).ErrorCode.Should().Be("AUTH_NOT_AUTHORIZED");
    }

    [Fact]
    public async Task A_customer_sees_only_its_own_notifications()
    {
        var alice = await RegisterAsync(Email());
        var bob = await RegisterAsync(Email());
        await factory.PublishAsync("ClaimApproved", "claims", ClaimApproved(alice));
        var bobsEvent = Guid.NewGuid();
        await factory.PublishAsync("ClaimApproved", "claims", ClaimApproved(bob), eventId: bobsEvent);
        var bobsNotification = (await NotificationOfAsync(bobsEvent)).GetProperty("id").GetGuid();

        var page = await Ok(factory.Customer(alice).SendAsync(
            "query { getNotifications(pagination: { pageSize: 100 }) { items { recipientId } } }"), "getNotifications");
        page.GetProperty("items").EnumerateArray().Should().NotBeEmpty()
            .And.OnlyContain(n => n.GetProperty("recipientId").GetGuid() == alice);

        (await Ok(factory.Customer(alice).SendAsync("query($id: UUID!) { getNotification(id: $id) { id } }", new { id = bobsNotification }),
            "getNotification")).ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task Ses_feedback_confirms_delivery_or_records_a_bounce()
    {
        async Task<(Guid EventId, string MessageId)> SentAsync()
        {
            var customer = await RegisterAsync(Email());
            var eventId = Guid.NewGuid();
            await factory.PublishAsync("ClaimApproved", "claims", ClaimApproved(customer), eventId: eventId);
            await factory.DeliverDueAsync();
            var sent = await NotificationOfAsync(eventId);
            return (eventId, sent.GetProperty("deliveries")[0].GetProperty("providerMessageId").GetString()!);
        }

        var (delivered, deliveredId) = await SentAsync();
        var record = JsonSerializer.Serialize(new { eventType = "Delivery", mail = new { messageId = deliveredId }, delivery = new { timestamp = "2027-03-01T08:01:00Z" } });
        (await factory.Processor.ProcessAsync(record, CancellationToken.None)).Should().Be(ProcessingOutcome.Processed);
        (await factory.Processor.ProcessAsync(record, CancellationToken.None)).Should().Be(ProcessingOutcome.Duplicate);
        Status(await NotificationOfAsync(delivered)).Should().Be("DELIVERED");

        var (bounced, bouncedId) = await SentAsync();
        await factory.Processor.ProcessAsync(JsonSerializer.Serialize(new
        {
            eventType = "Bounce", mail = new { messageId = bouncedId }, bounce = new { bounceType = "Permanent", bounceSubType = "NoEmail" },
        }), CancellationToken.None);
        var failed = await NotificationOfAsync(bounced);
        Status(failed).Should().Be("FAILED");
        failed.GetProperty("failureCode").GetString().Should().Be("ses.bounce.permanent");

        (await factory.Processor.ProcessAsync(JsonSerializer.Serialize(new { eventType = "Delivery", mail = new { messageId = "unknown" } }),
            CancellationToken.None)).Should().Be(ProcessingOutcome.Ignored);
    }

    [Fact]
    public async Task Statistics_count_the_tenants_notifications()
    {
        var tenant = Guid.NewGuid();
        var customer = await RegisterAsync(Email(), tenantId: tenant);
        await factory.PublishAsync("ClaimApproved", "claims", ClaimApproved(customer), tenantId: tenant);
        await factory.PublishAsync("ClaimApproved", "claims", ClaimApproved(Guid.NewGuid()), tenantId: tenant); // unknown recipient
        await factory.DeliverDueAsync();

        var stats = await Ok(factory.Admin(tenant).SendAsync(
            "query { getNotificationStatistics { total successRate byStatus { status count } byType { notificationType count failed } } }"),
            "getNotificationStatistics");

        stats.GetProperty("total").GetInt32().Should().Be(2);
        stats.GetProperty("successRate").GetDouble().Should().Be(0.5);
        stats.GetProperty("byType").EnumerateArray().Should().ContainSingle()
            .Which.GetProperty("failed").GetInt32().Should().Be(1);
    }
}
