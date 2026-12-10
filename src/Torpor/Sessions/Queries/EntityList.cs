using System.Collections.Generic;
using System.Data.Common;
using Torpor.Sessions.Tracking;

namespace Torpor.Sessions.Queries;

/// <summary>
/// The materializer of <see cref="ISQLQuery{TResult}.List"/> for an entity (ADR-0006, Decision 6):
/// every row's entity, in order; two rows of one entity give the same instance twice.
/// </summary>
/// <typeparam name="TEntity">The entity type.</typeparam>
/// <typeparam name="TRows">The execution's native or ordered row source.</typeparam>
internal struct EntityList<TEntity, TRows> : IFetchingMaterializer<IList<TEntity>>
    where TEntity : class
    where TRows : struct, IEntityRows<TEntity>
{
    private readonly List<TEntity> _entities;

    // Begin mutates the constrained row source; readonly would prepare a discarded copy.
#pragma warning disable IDE0044
    private TRows _rows;
#pragma warning restore IDE0044

    public EntityList(TRows rows)
    {
        _rows = rows;
        _entities = [];
    }

    /// <summary>Gets the entities, once the row source ended its reading.</summary>
    public IList<TEntity> Result
    {
        get
        {
            _rows.End();

            return _entities;
        }
    }

    public readonly IEntityStaging Staging => _rows.Staging;

    public void Stage(bool staged) => _rows.Stage(staged);

    /// <summary>The fetched parents are the result itself: the list this materializer filled.</summary>
    public readonly IReadOnlyList<object> ParentsOf(IList<TEntity> result) =>
        (IReadOnlyList<object>)result;

    public void Begin(DbDataReader reader) => _rows.Begin(reader);

    public bool Take(DbDataReader reader)
    {
        _entities.Add(_rows.Read(reader));

        return true;
    }
}
