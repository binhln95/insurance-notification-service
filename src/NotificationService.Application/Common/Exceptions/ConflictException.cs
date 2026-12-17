namespace NotificationService.Application.Common.Exceptions;

/// <summary>The request conflicts with existing data, e.g. a duplicate submission.</summary>
public sealed class ConflictException(string code, string message, Exception? innerException = null)
    : Exception(message, innerException)
{
    /// <summary>Stable, machine-readable reason, e.g. <c>template.already_exists</c>.</summary>
    public string Code { get; } = code;
}
