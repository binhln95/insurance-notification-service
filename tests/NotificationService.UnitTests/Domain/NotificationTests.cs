using FluentAssertions;
using NotificationService.Domain.Common;
using NotificationService.Domain.Notifications;

namespace NotificationService.UnitTests.Domain;

public class NotificationTests
{
    private static readonly DateTime Now = new(2027, 3, 1, 8, 0, 0, DateTimeKind.Utc);
    private static readonly RetryPolicy NoJitter = new(RetryPolicy.Default.Delays, 0);

    internal static NotificationDraft Draft(string? address = "jane@example.com", NotificationChannel channel = NotificationChannel.Email) =>
        new(Guid.NewGuid(), "PaymentConfirmation", NotificationCategory.Transactional, channel, Guid.NewGuid(), address,
            Guid.NewGuid().ToString(), "PaymentSucceeded", Subject: "We received your payment", Content: "<p>Thanks</p>");

    private static Notification Processing()
    {
        var notification = Notification.Create(Draft(), Now);
        notification.StartProcessing(Now, Now.AddMinutes(2));
        return notification;
    }

    [Fact]
    public void A_new_notification_is_pending_and_due_at_once()
    {
        var notification = Notification.Create(Draft("  Jane@Example.com "), Now);

        notification.Status.Should().Be(NotificationStatus.Pending);
        notification.NextAttemptAt.Should().Be(Now);
        notification.IsDue(Now).Should().BeTrue();
        notification.RecipientAddress.Should().Be("jane@example.com");
    }

    [Fact]
    public void Accepted_attempt_makes_it_sent_not_delivered()
    {
        var notification = Processing();

        notification.RecordAttempt("ses", DeliveryOutcome.Accepted("ses-1"), Now, Now.AddSeconds(1), NoJitter, 0.5);

        notification.Status.Should().Be(NotificationStatus.Sent);
        notification.SentAt.Should().Be(Now.AddSeconds(1));
        notification.DeliveredAt.Should().BeNull();
        notification.ProviderMessageId.Should().Be("ses-1");
        notification.Deliveries.Should().ContainSingle().Which.AttemptNumber.Should().Be(1);
    }

    [Fact]
    public void Transient_failure_schedules_the_next_attempt_from_the_policy()
    {
        var notification = Processing();

        notification.RecordAttempt("ses", DeliveryOutcome.Transient("ses.throttled", "slow down"), Now, Now, NoJitter, 0.5);

        notification.Status.Should().Be(NotificationStatus.Pending);
        notification.NextAttemptAt.Should().Be(Now.AddSeconds(30));
        notification.FailureCode.Should().Be("ses.throttled");
        notification.IsDue(Now.AddSeconds(29)).Should().BeFalse();
        notification.IsDue(Now.AddSeconds(30)).Should().BeTrue();
    }

    [Fact]
    public void Gives_up_after_the_last_attempt_of_the_policy()
    {
        var notification = Notification.Create(Draft(), Now);
        var clock = Now;
        for (var attempt = 1; attempt <= NoJitter.MaxAttempts; attempt++)
        {
            clock = notification.NextAttemptAt!.Value;
            notification.StartProcessing(clock, clock.AddMinutes(2));
            notification.RecordAttempt("ses", DeliveryOutcome.Transient("ses.unavailable", "down"), clock, clock, NoJitter, 0.5);
        }

        notification.Status.Should().Be(NotificationStatus.Failed);
        notification.FailureCode.Should().Be(Notification.RetriesExhaustedCode);
        notification.Deliveries.Should().HaveCount(5);
        notification.NextAttemptAt.Should().BeNull();
    }

    [Fact]
    public void Permanent_failure_is_not_retried()
    {
        var notification = Processing();

        notification.RecordAttempt("ses", DeliveryOutcome.Permanent("ses.message_rejected", "bad address"), Now, Now, NoJitter, 0.5);

        notification.Status.Should().Be(NotificationStatus.Failed);
        notification.FailureCode.Should().Be("ses.message_rejected");
        notification.NextAttemptAt.Should().BeNull();
    }

    [Fact]
    public void An_abandoned_lease_can_be_taken_again_but_a_live_one_cannot()
    {
        var notification = Processing();

        var take = () => notification.StartProcessing(Now.AddMinutes(1), Now.AddMinutes(3));
        take.Should().Throw<DomainException>().Which.Code.Should().Be("notification.not_due");

        notification.StartProcessing(Now.AddMinutes(2), Now.AddMinutes(4));
        notification.NextAttemptAt.Should().Be(Now.AddMinutes(4));
    }

    [Fact]
    public void Provider_feedback_confirms_delivery_or_fails_on_a_bounce()
    {
        var delivered = Processing();
        delivered.RecordAttempt("ses", DeliveryOutcome.Accepted("m-1"), Now, Now, NoJitter, 0.5);
        delivered.ApplyFeedback(DeliveryFeedback.Delivered, Now.AddMinutes(1)).Should().BeTrue();
        delivered.Status.Should().Be(NotificationStatus.Delivered);
        delivered.Deliveries[0].Status.Should().Be(DeliveryAttemptStatus.Delivered);
        delivered.ApplyFeedback(DeliveryFeedback.Delivered, Now.AddMinutes(2)).Should().BeFalse("already delivered");

        var bounced = Processing();
        bounced.RecordAttempt("ses", DeliveryOutcome.Accepted("m-2"), Now, Now, NoJitter, 0.5);
        bounced.ApplyFeedback(DeliveryFeedback.Bounced, Now.AddMinutes(1), "ses.bounce.permanent", "General").Should().BeTrue();
        bounced.Status.Should().Be(NotificationStatus.Failed);
        bounced.FailureCode.Should().Be("ses.bounce.permanent");
    }

    [Fact]
    public void Only_a_pending_notification_can_be_cancelled()
    {
        var pending = Notification.Create(Draft(), Now);
        pending.Cancel("Customer asked", Now);
        pending.Status.Should().Be(NotificationStatus.Cancelled);

        var cancelProcessing = () => Processing().Cancel("too late", Now);
        cancelProcessing.Should().Throw<DomainException>().Which.Code.Should().Be("notification.not_cancellable");
    }

    [Fact]
    public void A_failed_notification_without_address_keeps_its_content_and_can_be_retried_with_one()
    {
        var failed = Notification.CreateFailed(Draft(address: null), Notification.RecipientUnresolvedCode, "no address", Now);
        failed.Status.Should().Be(NotificationStatus.Failed);
        failed.Content.Should().NotBeNull();

        var withoutAddress = () => failed.Retry(Now);
        withoutAddress.Should().Throw<DomainException>().Which.Code.Should().Be(Notification.RecipientUnresolvedCode);

        failed.Retry(Now.AddMinutes(5), "jane@example.com");
        failed.Status.Should().Be(NotificationStatus.Pending);
        failed.NextAttemptAt.Should().Be(Now.AddMinutes(5));
        failed.FailureCode.Should().BeNull();
    }

    [Fact]
    public void An_invalid_address_is_not_stored_on_a_failed_notification()
    {
        var failed = Notification.CreateFailed(Draft("not-an-email"), RecipientAddress.InvalidCode, "invalid", Now);

        failed.RecipientAddress.Should().BeNull();
        failed.FailureCode.Should().Be(RecipientAddress.InvalidCode);
    }

    [Fact]
    public void A_sendable_notification_needs_an_address_and_content()
    {
        var noAddress = () => Notification.Create(Draft(address: null), Now);
        noAddress.Should().Throw<DomainException>().Which.Code.Should().Be(Notification.RecipientUnresolvedCode);

        var noContent = () => Notification.Create(Draft() with { Content = null }, Now);
        noContent.Should().Throw<DomainException>().Which.Code.Should().Be("notification.content_required");
    }

    [Fact]
    public void Retry_round_starts_a_fresh_count_but_attempt_numbers_keep_growing()
    {
        var notification = Processing();
        notification.RecordAttempt("ses", DeliveryOutcome.Permanent("ses.rejected", "no"), Now, Now, NoJitter, 0.5);
        notification.Retry(Now);
        notification.StartProcessing(Now, Now.AddMinutes(2));
        notification.RecordAttempt("ses", DeliveryOutcome.Transient("ses.unavailable", "down"), Now, Now, NoJitter, 0.5);

        notification.RoundAttempts.Should().Be(1);
        notification.Deliveries.Select(d => d.AttemptNumber).Should().Equal(1, 2);
        notification.Status.Should().Be(NotificationStatus.Pending, "the new round still has retries left");
    }
}
