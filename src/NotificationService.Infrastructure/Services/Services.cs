using NotificationService.Application.Common.Interfaces;

namespace NotificationService.Infrastructure.Services;

internal sealed class DateTimeProvider : IDateTimeProvider
{
    public DateTime UtcNow => DateTime.UtcNow;
}

internal sealed class RandomSource : IRandomSource
{
    public double NextDouble() => Random.Shared.NextDouble();
}

/// <summary>Scoped: set from the <c>x-correlation-id</c> header by the API, or from the consumed event by the consumer.</summary>
internal sealed class CorrelationContext : ICorrelationContext
{
    private string? _correlationId;

    public string CorrelationId => _correlationId ??= Guid.NewGuid().ToString();

    public void Set(string correlationId)
    {
        var trimmed = correlationId?.Trim();
        _correlationId = string.IsNullOrEmpty(trimmed) ? Guid.NewGuid().ToString() : trimmed[..Math.Min(100, trimmed.Length)];
    }
}
