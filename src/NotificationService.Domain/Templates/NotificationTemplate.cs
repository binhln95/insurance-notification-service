using NotificationService.Domain.Common;
using NotificationService.Domain.Notifications;

namespace NotificationService.Domain.Templates;

public enum TemplateStatus
{
    Active,
    Inactive,
}

/// <summary>
/// One version of a message template (business document 3.4, Notification Template aggregate 9.2). A version's content never
/// changes once created: an update creates the next version, so every notification can be traced to the exact text it was
/// rendered from. At most one version of a (tenant, code, channel, language) is Active; the application enforces it when it
/// activates one.
/// </summary>
/// <remarks>
/// <see cref="TenantId"/> <c>null</c> marks a platform default, used by every tenant that has no active template of its own.
/// </remarks>
public sealed class NotificationTemplate : AggregateRoot<Guid>
{
    public const int SmsMaxLength = 1600;
    public const int PushMaxLength = 4000;
    public const int BodyMaxLength = 100_000;

    private NotificationTemplate()
    {
    }

    private NotificationTemplate(
        Guid? tenantId, string code, string name, NotificationChannel channel, NotificationCategory category, string language,
        int version, string? subjectTemplate, string bodyTemplate, DateTime now)
        : base(Uuid7.NewGuid())
    {
        Guard.Utc(now, nameof(now));
        TenantId = tenantId;
        Code = Guard.Identifier(code, "template.code_invalid", "Code");
        Name = Guard.NotEmpty(name, "template.name_invalid", "Name", 200);
        Channel = channel;
        Category = category;
        Language = Guard.Language(language, "template.language_invalid");
        Version = version;
        (SubjectTemplate, BodyTemplate) = ValidateContent(channel, subjectTemplate, bodyTemplate);
        Status = TemplateStatus.Inactive;
        CreatedAt = now;
        UpdatedAt = now;
    }

    public Guid? TenantId { get; private set; }

    /// <summary>Stable code the event mappings refer to, e.g. <c>PaymentConfirmation</c>.</summary>
    public string Code { get; private set; } = null!;

    public string Name { get; private set; } = null!;

    public NotificationChannel Channel { get; private set; }

    /// <summary>Category of the notifications rendered from it; decides which preference rules apply.</summary>
    public NotificationCategory Category { get; private set; }

    public string Language { get; private set; } = null!;

    public int Version { get; private set; }

    /// <summary>Email only; <c>null</c> for SMS. For push, the notification title.</summary>
    public string? SubjectTemplate { get; private set; }

    /// <summary>HTML for email, plain text for SMS and push.</summary>
    public string BodyTemplate { get; private set; } = null!;

    public TemplateStatus Status { get; private set; }

    public DateTime CreatedAt { get; private set; }

    public DateTime UpdatedAt { get; private set; }

    public bool IsPlatformDefault => TenantId is null;

    /// <summary>Version 1 of a new template, Inactive until activated.</summary>
    public static NotificationTemplate Create(
        Guid? tenantId, string code, string name, NotificationChannel channel, NotificationCategory category, string language,
        string? subjectTemplate, string bodyTemplate, DateTime now) =>
        new(tenantId, code, name, channel, category, language, 1, subjectTemplate, bodyTemplate, now);

    /// <summary>The next version, with new content (Inactive until activated). This version is left untouched.</summary>
    public NotificationTemplate NextVersion(
        int latestVersion, string? name, NotificationCategory? category, string? subjectTemplate, string bodyTemplate, DateTime now) =>
        new(TenantId, Code, name ?? Name, Channel, category ?? Category, Language, Math.Max(latestVersion, Version) + 1,
            subjectTemplate, bodyTemplate, now);

    /// <summary>The same template, owned by <paramref name="tenantId"/>: how a tenant customises a platform default.</summary>
    public NotificationTemplate CopyForTenant(Guid tenantId, string? name, string? subjectTemplate, string bodyTemplate, DateTime now) =>
        new(tenantId, Code, name ?? Name, Channel, Category, Language, 1, subjectTemplate, bodyTemplate, now);

    public void Activate(DateTime now)
    {
        Status = TemplateStatus.Active;
        UpdatedAt = now;
    }

    public void Deactivate(DateTime now)
    {
        Status = TemplateStatus.Inactive;
        UpdatedAt = now;
    }

    /// <summary>Renders subject and body. Values are HTML-encoded in an email body.</summary>
    /// <exception cref="DomainException">A variable is missing (<see cref="TemplateRenderer.MissingVariableCode"/>).</exception>
    public RenderedMessage Render(IReadOnlyDictionary<string, string?> variables) =>
        new(
            SubjectTemplate is null ? null : TemplateRenderer.Render(SubjectTemplate, variables, htmlEncode: false),
            TemplateRenderer.Render(BodyTemplate, variables, htmlEncode: Channel == NotificationChannel.Email));

    private static (string? Subject, string Body) ValidateContent(NotificationChannel channel, string? subject, string? body)
    {
        var cleanSubject = Guard.Optional(subject, "template.subject_invalid", "Subject", Notification.SubjectMaxLength);
        var cleanBody = Guard.NotEmpty(body, "template.body_invalid", "Body", BodyMaxLength);

        switch (channel)
        {
            case NotificationChannel.Email when cleanSubject is null:
                throw new DomainException("template.subject_required", "An email template needs a subject.");
            case NotificationChannel.Sms when cleanBody.Length > SmsMaxLength:
                throw new DomainException("template.body_too_long", $"An SMS template must be at most {SmsMaxLength} characters.");
            case NotificationChannel.Push when cleanBody.Length > PushMaxLength:
                throw new DomainException("template.body_too_long", $"A push template must be at most {PushMaxLength} characters.");
        }

        // Fails on a malformed placeholder, so a broken template is refused when it is saved, not when a customer needs it.
        TemplateRenderer.Variables(cleanSubject);
        TemplateRenderer.Variables(cleanBody);
        return (channel == NotificationChannel.Sms ? null : cleanSubject, cleanBody);
    }
}

public sealed record RenderedMessage(string? Subject, string Body);
