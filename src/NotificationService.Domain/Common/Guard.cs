namespace NotificationService.Domain.Common;

internal static class Guard
{
    public static string NotEmpty(string? value, string code, string field, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new DomainException(code, $"{field} is required.");
        }

        var trimmed = value.Trim();
        if (trimmed.Length > maxLength)
        {
            throw new DomainException(code, $"{field} must be at most {maxLength} characters.");
        }

        return trimmed;
    }

    /// <summary>Trims an optional value; blank becomes <c>null</c>.</summary>
    public static string? Optional(string? value, string code, string field, int maxLength) =>
        string.IsNullOrWhiteSpace(value) ? null : NotEmpty(value, code, field, maxLength);

    /// <summary>
    /// A stable identifier such as a notification type or template code: letters, digits, '_', '-' and '.', e.g.
    /// <c>PaymentConfirmation</c> or <c>CLAIM_APPROVED</c>. Case is kept: <c>WelcomeEmail</c> stays readable.
    /// </summary>
    public static string Identifier(string? value, string code, string field, int maxLength = 100)
    {
        var trimmed = NotEmpty(value, code, field, maxLength);
        if (!trimmed.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.'))
        {
            throw new DomainException(code, $"{field} may contain only letters, digits, '_', '-' and '.'.");
        }

        return trimmed;
    }

    /// <summary>BCP 47 language tag, lower-cased primary subtag, e.g. <c>en</c>, <c>vi</c>, <c>en-SG</c>.</summary>
    public static string Language(string? value, string code = "notification.language_invalid") =>
        LanguageTag.TryNormalize(NotEmpty(value, code, "Language", 10))
        ?? throw new DomainException(code, $"'{value?.Trim()}' is not a language tag such as en or en-SG.");

    public static void Utc(DateTime value, string field)
    {
        if (value.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException($"{field} must be a UTC DateTime.", field);
        }
    }

    public static void NotEmpty(Guid value, string code, string field)
    {
        if (value == Guid.Empty)
        {
            throw new DomainException(code, $"{field} is required.");
        }
    }
}
