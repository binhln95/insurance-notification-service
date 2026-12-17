using NotificationService.Domain.Common;

namespace NotificationService.Domain.Notifications;

/// <summary>
/// When to try a transiently failed notification again (business document 4.3). <see cref="Delays"/>[n] is the wait before
/// attempt n + 1, so attempt 1 is immediate and the default schedule is 30 s, 2 min, 10 min, 30 min for attempts 2 to 5.
/// Each delay is spread by ± <see cref="JitterRatio"/> so that notifications failing together (a provider outage) do not all
/// retry in the same second.
/// </summary>
public sealed record RetryPolicy
{
    public static readonly RetryPolicy Default = new(
        [TimeSpan.Zero, TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(30)],
        jitterRatio: 0.2);

    public RetryPolicy(IReadOnlyList<TimeSpan> delays, double jitterRatio)
    {
        if (delays.Count == 0 || delays.Any(d => d < TimeSpan.Zero))
        {
            throw new DomainException("retry_policy.invalid", "A retry policy needs at least one delay, none negative.");
        }

        if (jitterRatio is < 0 or > 1)
        {
            throw new DomainException("retry_policy.invalid", "Jitter must be between 0 and 1.");
        }

        Delays = delays;
        JitterRatio = jitterRatio;
    }

    /// <summary>Wait before each attempt; its length is the maximum number of attempts.</summary>
    public IReadOnlyList<TimeSpan> Delays { get; }

    public double JitterRatio { get; }

    public int MaxAttempts => Delays.Count;

    /// <summary>
    /// The wait before attempt <paramref name="nextAttempt"/> (2 for the first retry), or <c>null</c> when no attempt is left.
    /// </summary>
    /// <param name="random">A number in [0, 1): 0.5 means no jitter. Injected so tests are deterministic.</param>
    public TimeSpan? DelayBefore(int nextAttempt, double random)
    {
        if (nextAttempt < 1 || nextAttempt > MaxAttempts)
        {
            return null;
        }

        var delay = Delays[nextAttempt - 1];
        var factor = 1 + (Math.Clamp(random, 0, 1) * 2 - 1) * JitterRatio;
        return TimeSpan.FromMilliseconds(delay.TotalMilliseconds * factor);
    }
}
