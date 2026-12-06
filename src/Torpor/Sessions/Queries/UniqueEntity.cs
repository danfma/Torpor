using System.Data.Common;
using Torpor.Conversion;
using Torpor.Sessions.Tracking;

namespace Torpor.Sessions.Queries;

/// <summary>
/// The materializer of <see cref="ISQLQuery{TResult}.UniqueResult"/> for an entity (ADR-0006,
/// Decision 6): no row gives <see langword="null"/>; rows that all give the same instance give it,
/// as NHibernate's <c>UniqueElement</c> compares by reference; the first row of a different
/// instance throws <see cref="NonUniqueResultException"/>. It reads until then or the end.
/// </summary>
/// <typeparam name="TEntity">The entity type.</typeparam>
internal struct UniqueEntity<TEntity> : IEntityMaterializer<TEntity, TEntity?>
    where TEntity : class
{
    private EntityRows<TEntity> _rows;
    private TEntity? _entity;

    public UniqueEntity(EntityRows<TEntity> rows) => _rows = rows;

    public readonly TEntity? Result => _entity;

    public readonly EntityTracker<TEntity> Tracker => _rows.Tracker;

    public void Begin(DbDataReader reader) => _rows.Begin(reader);

    public bool Take(DbDataReader reader)
    {
        var entity = _rows.Read(reader);

        if (_entity is not null && !ReferenceEquals(entity, _entity))
        {
            throw new NonUniqueResultException(
                $"UniqueResult() expected at most one {TypeNames.Of<TEntity>()}, but the query returned rows of different entities."
            );
        }

        _entity = entity;

        return true;
    }
}
