namespace NotificationService.Domain.Common;

/// <summary>Non-generic marker so infrastructure can find aggregates (timestamps, optimistic concurrency).</summary>
public interface IAggregateRoot;

/// <summary>
/// Consistency boundary: the only entity loaded and saved through a repository.
/// Children are modified only through methods on the root.
/// </summary>
public abstract class AggregateRoot<TId> : Entity<TId>, IAggregateRoot
    where TId : notnull
{
    protected AggregateRoot(TId id) : base(id)
    {
    }

    protected AggregateRoot()
    {
    }
}
