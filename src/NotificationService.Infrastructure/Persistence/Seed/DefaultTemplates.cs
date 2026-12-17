using NotificationService.Domain.Notifications;

namespace NotificationService.Infrastructure.Persistence.Seed;

/// <summary>
/// Platform default templates (tenant_id NULL), one per notification type of the event mappings in appsettings.json. Each uses
/// only fields the producing event really carries (see its service's domain events), plus {{RecipientName}}, so rendering never
/// fails for want of data. A tenant customises one by calling updateNotificationTemplate on it.
/// </summary>
/// <remarks>
/// Changing a body here and deploying publishes a new platform version (see <see cref="DefaultTemplateSeeder"/>); notifications
/// already created keep the version they were rendered from.
/// </remarks>
public static class DefaultTemplates
{
    public sealed record Definition(
        string Code, string Name, NotificationChannel Channel, NotificationCategory Category, string Language, string? Subject, string Body);

    public static readonly IReadOnlyList<Definition> All =
    [
        // --- Identity (needs the producer to include the link: Identity sends these itself until it publishes events) ---
        Email("EmailVerification", "Email verification", "Verify your email address",
            """
            <p>Please confirm that this is your email address to finish creating your account.</p>
            <p><a href="{{VerificationUrl}}">Verify my email address</a></p>
            <p>If you did not create an account, you can ignore this message.</p>
            """),
        Email("PasswordReset", "Password reset", "Reset your password",
            """
            <p>We received a request to reset your password.</p>
            <p><a href="{{ResetUrl}}">Choose a new password</a></p>
            <p>If you did not ask for this, ignore this message: your password stays unchanged.</p>
            """),

        // --- Customer: CustomerRegistered ---
        Email("WelcomeEmail", "Welcome", "Welcome to our insurance service",
            """
            <p>Thank you for choosing us. Your customer number is <strong>{{CustomerNumber}}</strong>.</p>
            <p>Keep it at hand when you contact us.</p>
            """),

        // --- Payment (insurance-billing-service): PaymentSucceeded, PaymentFailed ---
        Email("PaymentConfirmation", "Payment confirmation", "We received your payment",
            """
            <p>We received your payment of <strong>{{Amount}} {{Currency}}</strong>.</p>
            <p>Payment reference: {{PaymentId}}</p>
            <p>Thank you.</p>
            """),
        Email("PaymentFailure", "Payment failure", "Your payment did not go through",
            """
            <p>We could not process your payment (reason: {{FailureCode}}).</p>
            <p>Please check your payment method and try again. Payment reference: {{PaymentId}}</p>
            """),

        // --- Policy: PolicyIssued, PolicyExpired, PolicyRenewalReminder ---
        Email("PolicyIssued", "Policy issued", "Your insurance policy has been issued",
            """
            <p>Your insurance policy has been successfully issued.</p>
            <p>Policy Number: {{PolicyNumber}}</p>
            <p>Effective Date: {{EffectiveDate}}</p>
            <p>Expiration Date: {{ExpirationDate}}</p>
            <p>Thank you for choosing our insurance service.</p>
            """),
        Email("PolicyExpired", "Policy expired", "Your insurance policy {{PolicyNumber}} has expired",
            """
            <p>Your policy <strong>{{PolicyNumber}}</strong> expired on {{ExpirationDate}} and no longer covers you.</p>
            <p>Contact us to renew your cover.</p>
            """),
        Email("PolicyRenewalReminder", "Policy renewal reminder", "Your policy {{PolicyNumber}} is due for renewal",
            """
            <p>Your policy <strong>{{PolicyNumber}}</strong> expires on {{ExpirationDate}}.</p>
            <p>Renew it before then to stay covered without interruption.</p>
            """),

        // --- Claims: ClaimSubmitted, ClaimDocumentsRequested, ClaimApproved, ClaimRejected, ClaimSettled ---
        Email("ClaimSubmitted", "Claim submitted", "We received your claim {{ClaimNumber}}",
            """
            <p>We received your claim <strong>{{ClaimNumber}}</strong> for {{ClaimedAmount}} {{Currency}}.</p>
            <p>We will review it and keep you informed. Quote the claim number in any correspondence.</p>
            """),
        Email("ClaimDocumentsRequested", "Claim documents requested", "We need more documents for claim {{ClaimNumber}}",
            """
            <p>To continue with your claim <strong>{{ClaimNumber}}</strong>, we need the following documents:</p>
            <p>{{DocumentTypes}}</p>
            <p>Please upload them from your account.</p>
            """),
        Email("ClaimApproved", "Claim approved", "Your claim {{ClaimNumber}} has been approved",
            """
            <p>Good news: your claim <strong>{{ClaimNumber}}</strong> has been approved for <strong>{{ApprovedAmount}} {{Currency}}</strong>.</p>
            <p>We will let you know when the payment has been made.</p>
            """),
        Email("ClaimRejected", "Claim rejected", "Decision on your claim {{ClaimNumber}}",
            """
            <p>After review, we are unable to approve your claim <strong>{{ClaimNumber}}</strong>.</p>
            <p>You will find the reasons in your account. Contact us if you would like to discuss the decision.</p>
            """),
        Email("ClaimPayoutConfirmation", "Claim payout confirmation", "Payment for claim {{ClaimNumber}} completed",
            """
            <p>We have paid <strong>{{SettlementAmount}} {{Currency}}</strong> for your claim <strong>{{ClaimNumber}}</strong>.</p>
            <p>Depending on your bank, it may take a few days to appear in your account.</p>
            """),
    ];

    private static Definition Email(string code, string name, string subject, string content) =>
        new(code, name, NotificationChannel.Email, NotificationCategory.Transactional, "en", subject, Layout(content));

    /// <summary>The shared email frame: greeting, content, signature.</summary>
    private static string Layout(string content) =>
        $"""
        <h2>Hello {"{{RecipientName}}"},</h2>
        {content.Trim()}
        <p style="color:#666;font-size:12px">This is an automated message. Please do not reply.</p>
        """;
}
