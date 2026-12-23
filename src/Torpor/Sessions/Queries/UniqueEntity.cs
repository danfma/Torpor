using System.Collections.Generic;
using System.Data.Common;
using Torpor.Conversion;
using Torpor.Sessions.Tracking;
using Torpor.Sql;

namespace Torpor.Sessions.Queries;

/// <summary>
/// The materializer of <see cref="ISQLQuery{TResult}.UniqueResult"/> for an entity (ADR-0006,
/// Decision 6; ADR-0033, Decision 5): no row gives <see langword="null"/>; rows that match the
/// first instance (by reference when tracked, or by identifier when untracked) keep and return that
/// first instance; the first row of a different entity throws
/// <see cref="NonUniqueResultException"/>, unless the row source ends by throwing first (a stale
/// locked row, ADR-0020), which wins. It reads until then or the end.
/// </summary>
/// <typeparam name="TEntity">The entity type.</typeparam>
/// <typeparam name="TRows">The execution's native or ordered row source.</typeparam>
internal struct UniqueEntity<TEntity, TRows> : IFetchingMaterializer<TEntity?>
    where TEntity : class
    where TRows : struct, IEntityRows<TEntity>
{
    // Begin mutates the constrained row source; readonly would prepare a discarded copy.
#pragma warning disable IDE0044
    private TRows _rows;
#pragma warning restore IDE0044
    private TEntity? _entity;

    public UniqueEntity(TRows rows) => _rows = rows;

    /// <summary>Gets the entity, once the row source ended its reading.</summary>
    public TEntity? Result
    {
        get
        {
            _rows.End();

            return _entity;
        }
    }

    public readonly IEntityStaging Staging => _rows.Staging;

    public void Stage(bool staged) => _rows.Stage(staged);

    public readonly IReadOnlyList<object> ParentsOf(TEntity? result) =>
        result is null ? [] : [result];

    public void Begin(DbDataReader reader) => _rows.Begin(reader);

    public bool Take(DbDataReader reader)
    {
        var entity = _rows.Read(reader);

        if (_entity is null)
        {
            _entity = entity;

            return true;
        }

        if (!_rows.IsSameEntity(_entity, entity))
        {
            // A stale row read so far outranks the non-uniqueness: the session must hear of it.
            _rows.End();

            throw new NonUniqueResultException(
                $"UniqueResult() expected at most one {TypeNames.Of<TEntity>()}, but the query returned rows of different entities."
            );
        }

        return true;
    }
}
