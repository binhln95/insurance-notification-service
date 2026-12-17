namespace NotificationService.Application.Common.Exceptions;

/// <summary>The caller is authenticated but not allowed to perform the request.</summary>
public sealed class ForbiddenException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}
