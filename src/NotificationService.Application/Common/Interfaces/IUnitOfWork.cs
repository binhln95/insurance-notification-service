namespace NotificationService.Application.Common.Interfaces;

/// <summary>
/// Commits every change made to loaded aggregates in one transaction,
/// together with the domain events they raised (transactional outbox).
/// </summary>
public interface IUnitOfWork
{
    /// <exception cref="Exceptions.ConcurrencyException">Another request changed the same aggregate first.</exception>
    /// <exception cref="Exceptions.ConflictException">A uniqueness rule was violated by a concurrent request.</exception>
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
