namespace NotificationService.Application.Common.Exceptions;

/// <summary>Another request changed the same aggregate after it was loaded. The client should reload and retry.</summary>
public sealed class ConcurrencyException(Exception? innerException = null)
    : Exception("The record was changed by another request. Reload it and try again.", innerException);
