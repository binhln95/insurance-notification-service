using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NotificationService.Application.Common.Interfaces;
using NotificationService.Domain.Common;
using NotificationService.Domain.Notifications;
using NotificationService.Domain.Preferences;
using NotificationService.Domain.Recipients;
using NotificationService.Domain.Templates;

namespace NotificationService.Application.Notifications;

/// <summary>A notification to compose, from an event or from sendNotification.</summary>
/// <param name="Address">An explicit address (from the event or the request); otherwise the recipient directory's.</param>
/// <param name="Variables">Template data: the event's fields, or the request's variables.</param>
public sealed record CompositionRequest(
    Guid TenantId,
    string NotificationType,
    string TemplateCode,
    NotificationChannel Channel,
    Guid? RecipientId,
    string? Address,
    string? Language,
    IReadOnlyDictionary<string, string?> Variables,
    string SourceEventId,
    string? SourceEventType,
    int Priority,
    string? CorrelationId,
    Guid? RequestedBy);

/// <summary>
/// Turns a request into a notification (business document 6.1: "transforms them into notification requests, renders notification
/// templates"): picks the active template, renders it, applies the recipient's preferences and resolves the address. It never
/// sends: delivery is the background worker's, so event handlers stay short.
/// </summary>
/// <remarks>
/// The result is always a notification, even when nothing can be sent: Failed with the reason (no template, render error, no or
/// invalid address) or Cancelled (opted out). Operations see every message the platform meant to send and why it did not.
/// A notification Failed for want of an address keeps its rendered content and can be retried once the address is known.
/// </remarks>
public sealed class NotificationComposer(
    IRepository<NotificationTemplate, Guid> templates,
    IReadRepository<NotificationPreference, Guid> preferences,
    IReadRepository<NotificationRecipient, Guid> recipients,
    IDateTimeProvider clock,
    IOptions<NotificationOptions> options,
    ILogger<NotificationComposer> logger)
{
    public const string TemplateNotFoundCode = "template.not_found";

    public async Task<Notification> ComposeAsync(CompositionRequest request, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var now = clock.UtcNow;
        var recipient = request.RecipientId is { } recipientId
            ? await recipients.FirstOrDefaultAsync(new RecipientSpec(recipientId), cancellationToken)
            : null;

        var language = FirstLanguage(request.Language, recipient?.Language, settings.DefaultLanguage);
        var address = string.IsNullOrWhiteSpace(request.Address) ? recipient?.AddressFor(request.Channel) : request.Address.Trim();
        var draft = new NotificationDraft(
            request.TenantId, request.NotificationType, NotificationCategory.Transactional, request.Channel, request.RecipientId, address,
            request.SourceEventId, request.SourceEventType, Language: language, Priority: request.Priority,
            CorrelationId: request.CorrelationId, RequestedBy: request.RequestedBy);

        // 1. Template.
        var template = await FindTemplateAsync(request.TemplateCode, request.Channel, language, settings.DefaultLanguage, cancellationToken);
        if (template is null)
        {
            return Failed(draft, TemplateNotFoundCode,
                $"No active {request.Channel} template '{request.TemplateCode}' in {language} or {settings.DefaultLanguage}.", now);
        }

        draft = draft with
        {
            Category = template.Category,
            TemplateId = template.Id,
            TemplateVersion = template.Version,
            Language = template.Language,
        };

        // 2. Content. Rendered before the address is checked, so a notification without an address can be retried later.
        RenderedMessage rendered;
        try
        {
            rendered = template.Render(WithStandardVariables(request.Variables, recipient, settings));
        }
        catch (DomainException ex)
        {
            return Failed(draft, ex.Code, ex.Message, now);
        }

        draft = draft with { Subject = rendered.Subject, Content = rendered.Body };

        // 3. Preferences: marketing needs consent; transactional goes unless turned off; mandatory types always go.
        if (request.RecipientId is { } id)
        {
            var choices = await preferences.ListAsync(new RecipientPreferencesSpec(id, request.Channel), cancellationToken);
            if (PreferencePolicy.Blocks(template.Category, request.NotificationType, request.Channel, choices, settings.MandatoryTypes) is { } reason)
            {
                logger.LogInformation("{NotificationType} for recipient {RecipientId} on {Channel} suppressed: {Reason}",
                    request.NotificationType, id, request.Channel, reason);
                return Notification.CreateSuppressed(draft, reason, now);
            }
        }

        // 4. Address.
        if (string.IsNullOrWhiteSpace(address))
        {
            return Failed(draft, Notification.RecipientUnresolvedCode,
                request.RecipientId is null
                    ? "The request names neither a recipient nor an address."
                    : $"No {request.Channel} address for recipient {request.RecipientId}: none in the event, none registered.", now);
        }

        if (!RecipientAddress.IsValid(request.Channel, address))
        {
            return Failed(draft, RecipientAddress.InvalidCode, $"'{RecipientAddress.Mask(address)}' is not a valid {request.Channel} address.", now);
        }

        return Notification.Create(draft, now);
    }

    /// <summary>
    /// The active template to use: in the requested language, then its primary language (en-SG → en), then the default
    /// language; for each, the tenant's own before the platform default.
    /// </summary>
    internal async Task<NotificationTemplate?> FindTemplateAsync(
        string code, NotificationChannel channel, string language, string defaultLanguage, CancellationToken cancellationToken)
    {
        var candidates = new List<string> { language };
        if (language.Split('-')[0] is var primary && primary != language)
        {
            candidates.Add(primary);
        }

        if (!candidates.Contains(defaultLanguage))
        {
            candidates.Add(defaultLanguage);
        }

        var active = await templates.ListAsync(new ActiveTemplatesSpec(code, channel, candidates), cancellationToken);
        return candidates
            .Select(lang => active
                .Where(t => t.Language == lang)
                .OrderBy(t => t.IsPlatformDefault)
                .ThenByDescending(t => t.Version)
                .FirstOrDefault())
            .FirstOrDefault(t => t is not null);
    }

    private Notification Failed(NotificationDraft draft, string code, string reason, DateTime now)
    {
        logger.LogWarning("{NotificationType} on {Channel} (source {SourceEventId}) cannot be sent: {Code} {Reason}",
            draft.NotificationType, draft.Channel, draft.SourceEventId, code, reason);
        return Notification.CreateFailed(draft, code, reason, now);
    }

    /// <summary>The first usable language tag; an unusable one (e.g. a typo in an event) falls through to the next choice.</summary>
    private static string FirstLanguage(params string?[] languages) =>
        languages.Select(LanguageTag.TryNormalize).FirstOrDefault(l => l is not null) ?? "en";

    private static Dictionary<string, string?> WithStandardVariables(
        IReadOnlyDictionary<string, string?> variables, NotificationRecipient? recipient, NotificationOptions settings)
    {
        var all = new Dictionary<string, string?>(variables, StringComparer.OrdinalIgnoreCase);
        all.TryAdd("RecipientName", recipient?.DisplayName ?? settings.DefaultRecipientName);
        return all;
    }
}
