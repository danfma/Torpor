using System.Collections.Generic;
using System.Data.Common;
using Torpor.Sessions.Tracking;

namespace Torpor.Sessions.Queries;

/// <summary>
/// The materializer of <see cref="ISQLQuery{TResult}.List"/> for an entity (ADR-0006, Decision 6):
/// every row's entity, in order; two rows of one entity give the same instance twice.
/// </summary>
/// <typeparam name="TEntity">The entity type.</typeparam>
internal struct EntityList<TEntity> : IEntityMaterializer<TEntity, IList<TEntity>>
    where TEntity : class
{
    private readonly List<TEntity> _entities;

    private EntityRows<TEntity> _rows;

    public EntityList(EntityRows<TEntity> rows)
    {
        _rows = rows;
        _entities = [];
    }

    public readonly IList<TEntity> Result => _entities;

    public readonly EntityTracker<TEntity> Tracker => _rows.Tracker;

    public void Begin(DbDataReader reader) => _rows.Begin(reader);

    public readonly bool Take(DbDataReader reader)
    {
        _entities.Add(_rows.Read(reader));

        return true;
    }
}
