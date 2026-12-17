namespace NotificationService.Domain.Common;

/// <summary>BCP 47 language tags as templates and recipients use them: <c>en</c>, <c>vi</c>, <c>en-SG</c>.</summary>
public static class LanguageTag
{
    /// <summary>Trimmed, primary subtag lower-cased; <c>null</c> when <paramref name="value"/> is not a language tag.</summary>
    public static string? TryNormalize(string? value)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > 10)
        {
            return null;
        }

        var parts = trimmed.Split('-');
        if (parts[0].Length is < 2 or > 3 || !parts.All(p => p.Length > 0 && p.All(char.IsAsciiLetterOrDigit)))
        {
            return null;
        }

        parts[0] = parts[0].ToLowerInvariant();
        return string.Join('-', parts);
    }
}
