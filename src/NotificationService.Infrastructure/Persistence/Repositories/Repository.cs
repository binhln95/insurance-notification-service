using System.Linq.Expressions;
using NotificationService.Application.Common.Interfaces;
using NotificationService.Application.Common.Specifications;
using NotificationService.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace NotificationService.Infrastructure.Persistence.Repositories;

/// <summary>
/// EF Core implementation of <see cref="IRepository{TAggregate, TId}"/>, registered as an open generic:
/// any aggregate mapped in <see cref="NotificationDbContext"/> gets a repository without writing a class.
/// </summary>
/// <remarks>
/// Tenant isolation is not done here: <see cref="NotificationDbContext"/> applies a global query filter,
/// so every query below, including <see cref="GetByIdAsync"/>, only sees the current tenant's rows.
/// Owned children (e.g. a notification's deliveries) are loaded with their aggregate automatically.
/// Derive from this class only when an aggregate needs a query a specification cannot express.
/// </remarks>
internal class Repository<TAggregate, TId>(NotificationDbContext db) : IRepository<TAggregate, TId>
    where TAggregate : AggregateRoot<TId>
    where TId : notnull
{
    protected NotificationDbContext Db { get; } = db;

    protected DbSet<TAggregate> Set => Db.Set<TAggregate>();

    public virtual Task<TAggregate?> GetByIdAsync(TId id, CancellationToken cancellationToken = default) =>
        Set.FirstOrDefaultAsync(HasId(id), cancellationToken);

    public Task<bool> ExistsAsync(TId id, CancellationToken cancellationToken = default) =>
        Set.AnyAsync(HasId(id), cancellationToken);

    public Task<TAggregate?> FirstOrDefaultAsync(ISpecification<TAggregate> specification, CancellationToken cancellationToken = default) =>
        SpecificationEvaluator.Apply(Set, specification).FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<TAggregate>> ListAsync(ISpecification<TAggregate> specification, CancellationToken cancellationToken = default) =>
        await SpecificationEvaluator.Apply(Set, specification).ToListAsync(cancellationToken);

    public Task<int> CountAsync(ISpecification<TAggregate> specification, CancellationToken cancellationToken = default) =>
        SpecificationEvaluator.Apply(Set, specification, applyPaging: false).CountAsync(cancellationToken);

    public Task<bool> AnyAsync(ISpecification<TAggregate> specification, CancellationToken cancellationToken = default) =>
        SpecificationEvaluator.Apply(Set, specification, applyPaging: false).AnyAsync(cancellationToken);

    public void Add(TAggregate aggregate) => Set.Add(aggregate);

    public void Update(TAggregate aggregate)
    {
        // Tracked aggregates are already change-detected; calling Update on them would mark
        // every column as modified, so only attach aggregates that are not tracked yet.
        if (Db.Entry(aggregate).State == EntityState.Detached)
        {
            Set.Update(aggregate);
        }
    }

    public void Remove(TAggregate aggregate) => Set.Remove(aggregate);

    /// <summary>
    /// Builds <c>e =&gt; e.Id == id</c>. The generic <typeparamref name="TId"/> has no <c>==</c> in C#,
    /// but the concrete id type (Guid) does, and an expression tree can use it.
    /// The id is read from a closure so EF sends it as a SQL parameter rather than inlining it.
    /// </summary>
    protected static Expression<Func<TAggregate, bool>> HasId(TId id)
    {
        Expression<Func<TId>> idValue = () => id;
        var entity = Expression.Parameter(typeof(TAggregate), "e");
        var body = Expression.Equal(Expression.Property(entity, nameof(Entity<TId>.Id)), idValue.Body);
        return Expression.Lambda<Func<TAggregate, bool>>(body, entity);
    }
}
