using FluentAssertions;
using NotificationService.Domain.Common;
using NotificationService.Domain.Notifications;
using NotificationService.Domain.Preferences;
using NotificationService.Domain.Templates;

namespace NotificationService.UnitTests.Domain;

public class RetryPolicyTests
{
    [Theory]
    [InlineData(1, 0)]
    [InlineData(2, 30)]
    [InlineData(3, 120)]
    [InlineData(4, 600)]
    [InlineData(5, 1800)]
    public void Default_schedule_follows_business_document_4_3(int attempt, int seconds) =>
        RetryPolicy.Default.DelayBefore(attempt, random: 0.5).Should().Be(TimeSpan.FromSeconds(seconds));

    [Fact]
    public void No_attempt_after_the_last_one() => RetryPolicy.Default.DelayBefore(6, 0.5).Should().BeNull();

    [Fact]
    public void Jitter_spreads_the_delay_within_its_ratio()
    {
        RetryPolicy.Default.DelayBefore(2, random: 0).Should().Be(TimeSpan.FromSeconds(24));
        RetryPolicy.Default.DelayBefore(2, random: 1).Should().Be(TimeSpan.FromSeconds(36));
    }
}

public class TemplateRendererTests
{
    private static readonly Dictionary<string, string?> Data = new() { ["claimNumber"] = "CLM-2027-000042", ["name"] = "<b>Jane</b>" };

    [Fact]
    public void Fills_placeholders_case_insensitively() =>
        TemplateRenderer.Render("Claim {{ ClaimNumber }}", Data, htmlEncode: false).Should().Be("Claim CLM-2027-000042");

    [Fact]
    public void Encodes_values_in_html_so_event_data_cannot_inject_markup() =>
        TemplateRenderer.Render("<p>Hello {{Name}}</p>", Data, htmlEncode: true).Should().Be("<p>Hello &lt;b&gt;Jane&lt;/b&gt;</p>");

    [Fact]
    public void A_missing_variable_is_an_error_not_a_gap()
    {
        var render = () => TemplateRenderer.Render("Amount {{Amount}}", Data, htmlEncode: false);
        render.Should().Throw<DomainException>().Which.Code.Should().Be(TemplateRenderer.MissingVariableCode);
    }

    [Theory]
    [InlineData("Hello {{Name")]
    [InlineData("Hello {{1Name}}")]
    [InlineData("Hello {{Na me}}")]
    public void Malformed_placeholders_are_refused(string template)
    {
        var parse = () => TemplateRenderer.Variables(template);
        parse.Should().Throw<DomainException>().Which.Code.Should().Be(TemplateRenderer.SyntaxErrorCode);
    }

    [Fact]
    public void Lists_the_variables_once_in_order() =>
        TemplateRenderer.Variables("{{A}} {{b}} {{a}} {{C.d}}").Should().Equal("A", "b", "C.d");
}

public class NotificationTemplateTests
{
    private static readonly DateTime Now = new(2027, 3, 1, 8, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Email_template_needs_a_subject()
    {
        var create = () => NotificationTemplate.Create(null, "X", "X", NotificationChannel.Email, NotificationCategory.Transactional, "en", null, "body", Now);
        create.Should().Throw<DomainException>().Which.Code.Should().Be("template.subject_required");
    }

    [Fact]
    public void A_new_version_leaves_the_previous_one_untouched()
    {
        var v1 = NotificationTemplate.Create(Guid.NewGuid(), "ClaimApproved", "Claim approved", NotificationChannel.Email,
            NotificationCategory.Transactional, "EN", "Approved {{ClaimNumber}}", "<p>{{ClaimNumber}}</p>", Now);

        var v2 = v1.NextVersion(v1.Version, null, null, "Approved: {{ClaimNumber}}", "<p>Yes {{ClaimNumber}}</p>", Now);

        v1.Version.Should().Be(1);
        v1.BodyTemplate.Should().Be("<p>{{ClaimNumber}}</p>");
        v1.Language.Should().Be("en");
        v2.Version.Should().Be(2);
        v2.Code.Should().Be("ClaimApproved");
        v2.Status.Should().Be(TemplateStatus.Inactive);
        v2.Render(new Dictionary<string, string?> { ["ClaimNumber"] = "CLM-1" })
            .Should().Be(new RenderedMessage("Approved: CLM-1", "<p>Yes CLM-1</p>"));
    }

    [Fact]
    public void Sms_template_has_no_subject_and_a_length_limit()
    {
        var sms = NotificationTemplate.Create(null, "Otp", "OTP", NotificationChannel.Sms, NotificationCategory.Transactional, "en", "ignored", "Code {{Code}}", Now);
        sms.SubjectTemplate.Should().BeNull();

        var tooLong = () => NotificationTemplate.Create(null, "Long", "Long", NotificationChannel.Sms, NotificationCategory.Transactional, "en", null,
            new string('x', NotificationTemplate.SmsMaxLength + 1), Now);
        tooLong.Should().Throw<DomainException>().Which.Code.Should().Be("template.body_too_long");
    }
}

public class PreferencePolicyTests
{
    private static readonly Guid Tenant = Guid.NewGuid();
    private static readonly Guid Recipient = Guid.NewGuid();
    private static readonly string[] Mandatory = ["PasswordReset"];

    private static NotificationPreference Pref(string type, bool enabled, NotificationChannel channel = NotificationChannel.Email) =>
        NotificationPreference.Create(Tenant, Recipient, type, channel, enabled, null, DateTime.UtcNow);

    [Fact]
    public void Transactional_is_sent_unless_turned_off() =>
        PreferencePolicy.Blocks(NotificationCategory.Transactional, "ClaimApproved", NotificationChannel.Email, [], Mandatory).Should().BeNull();

    [Fact]
    public void A_type_specific_choice_beats_the_channel_wide_one()
    {
        var prefs = new[] { Pref("*", false), Pref("ClaimApproved", true) };

        PreferencePolicy.Blocks(NotificationCategory.Transactional, "ClaimApproved", NotificationChannel.Email, prefs, Mandatory).Should().BeNull();
        PreferencePolicy.Blocks(NotificationCategory.Transactional, "ClaimSubmitted", NotificationChannel.Email, prefs, Mandatory).Should().NotBeNull();
    }

    [Fact]
    public void Marketing_needs_explicit_consent()
    {
        PreferencePolicy.Blocks(NotificationCategory.Marketing, "Promo", NotificationChannel.Email, [], Mandatory).Should().NotBeNull();
        PreferencePolicy.Blocks(NotificationCategory.Marketing, "Promo", NotificationChannel.Email, [Pref("Promo", true)], Mandatory).Should().BeNull();
    }

    [Fact]
    public void Mandatory_types_ignore_preferences() =>
        PreferencePolicy.Blocks(NotificationCategory.Transactional, "PasswordReset", NotificationChannel.Email, [Pref("*", false)], Mandatory)
            .Should().BeNull();

    [Fact]
    public void Preferences_of_another_channel_do_not_apply() =>
        PreferencePolicy.Blocks(NotificationCategory.Transactional, "ClaimApproved", NotificationChannel.Email,
            [Pref("*", false, NotificationChannel.Sms)], Mandatory).Should().BeNull();
}

public class RecipientAddressTests
{
    [Theory]
    [InlineData(NotificationChannel.Email, " Jane.Doe@Example.COM ", "jane.doe@example.com")]
    [InlineData(NotificationChannel.Sms, "+65 9123-4567", "+6591234567")]
    [InlineData(NotificationChannel.Push, "fcm-token:abc", "fcm-token:abc")]
    public void Normalizes_valid_addresses(NotificationChannel channel, string input, string expected) =>
        RecipientAddress.Normalize(channel, input).Should().Be(expected);

    [Theory]
    [InlineData(NotificationChannel.Email, "jane@")]
    [InlineData(NotificationChannel.Email, "jane example.com")]
    [InlineData(NotificationChannel.Sms, "91234567")]
    [InlineData(NotificationChannel.Push, "has space")]
    public void Refuses_invalid_addresses(NotificationChannel channel, string input) =>
        RecipientAddress.IsValid(channel, input).Should().BeFalse();

    [Fact]
    public void Masks_addresses_for_logs()
    {
        RecipientAddress.Mask("jane@example.com").Should().Be("ja***@example.com");
        RecipientAddress.Mask("+6591234567").Should().Be("+65****4567");
    }
}
