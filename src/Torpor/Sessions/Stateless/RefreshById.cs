using System.Data.Common;
using Torpor.Sessions.Queries;

namespace Torpor.Sessions.Stateless;

/// <summary>
/// Refreshes an existing instance from the single row returned by <c>SelectById</c> or
/// <c>SelectByIdLocked</c> (ADR-0033, Decision 1), reporting whether a visible row existed.
/// </summary>
internal struct RefreshById<TEntity>(UntrackedEntities<TEntity> reader, TEntity entity)
    : IMaterializer<bool>
    where TEntity : class
{
    private bool _found;

    public readonly bool Result => _found;

    public readonly void Begin(DbDataReader dataReader) { }

    public bool Take(DbDataReader dataReader)
    {
        reader.RefreshRow(entity, dataReader);
        _found = true;

        return false;
    }
}
