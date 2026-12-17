using NotificationService.Application.Common.Specifications;
using NotificationService.Domain.Common;

namespace NotificationService.Application.Common.Interfaces;

/// <summary>
/// Generic read access to one aggregate type. One open-generic implementation serves every aggregate,
/// so a new aggregate needs no repository class: queries are expressed as <see cref="ISpecification{T}"/>.
/// </summary>
public interface IReadRepository<TAggregate, in TId>
    where TAggregate : AggregateRoot<TId>
    where TId : notnull
{
    /// <summary>Loads the whole aggregate, or <c>null</c> if it does not exist (or belongs to another tenant).</summary>
    Task<TAggregate?> GetByIdAsync(TId id, CancellationToken cancellationToken = default);

    Task<bool> ExistsAsync(TId id, CancellationToken cancellationToken = default);

    Task<TAggregate?> FirstOrDefaultAsync(ISpecification<TAggregate> specification, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<TAggregate>> ListAsync(ISpecification<TAggregate> specification, CancellationToken cancellationToken = default);

    /// <summary>Counts the rows matching the specification's criteria; its paging is ignored.</summary>
    Task<int> CountAsync(ISpecification<TAggregate> specification, CancellationToken cancellationToken = default);

    Task<bool> AnyAsync(ISpecification<TAggregate> specification, CancellationToken cancellationToken = default);
}

/// <summary>
/// Generic read/write access to one aggregate type.
/// </summary>
/// <remarks>
/// <see cref="Add"/>, <see cref="Update"/> and <see cref="Remove"/> only stage changes;
/// nothing is written until <see cref="IUnitOfWork.SaveChangesAsync"/> commits them in one transaction
/// (together with the aggregates' domain events). That is why they are not async.
/// </remarks>
public interface IRepository<TAggregate, in TId> : IReadRepository<TAggregate, TId>
    where TAggregate : AggregateRoot<TId>
    where TId : notnull
{
    void Add(TAggregate aggregate);

    /// <summary>
    /// Attaches an aggregate that was not loaded through this unit of work.
    /// Aggregates loaded through this repository are tracked and need no call.
    /// </summary>
    void Update(TAggregate aggregate);

    void Remove(TAggregate aggregate);
}
