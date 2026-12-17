namespace NotificationService.Application.Common.Exceptions;

/// <summary>The requested resource does not exist, or the caller's tenant cannot see it.</summary>
public sealed class NotFoundException(string resource, object key)
    : Exception($"{resource} '{key}' was not found.")
{
    public string Resource { get; } = resource;

    public string Key { get; } = key.ToString() ?? string.Empty;
}
