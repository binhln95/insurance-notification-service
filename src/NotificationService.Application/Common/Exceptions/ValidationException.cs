namespace NotificationService.Application.Common.Exceptions;

/// <summary>Raised by the validation pipeline when a request fails validation.</summary>
public sealed class ValidationException : Exception
{
    public ValidationException(IReadOnlyDictionary<string, string[]> errors)
        : base("One or more validation errors occurred.")
    {
        Errors = errors;
    }

    /// <summary>Error messages keyed by property name.</summary>
    public IReadOnlyDictionary<string, string[]> Errors { get; }
}
