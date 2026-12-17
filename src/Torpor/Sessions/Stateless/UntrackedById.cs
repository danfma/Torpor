using System.Data.Common;
using Torpor.Sessions.Queries;

namespace Torpor.Sessions.Stateless;

/// <summary>
/// Materializes at most one row of a stateless <c>Get</c> into a fresh untracked instance
/// (ADR-0033, Decisions 1 and 5).
/// </summary>
internal struct UntrackedById<TEntity>(UntrackedEntities<TEntity> reader) : IMaterializer<TEntity?>
    where TEntity : class
{
    private TEntity? _entity;

    public readonly TEntity? Result => _entity;

    public readonly void Begin(DbDataReader dataReader) { }

    public bool Take(DbDataReader dataReader)
    {
        _entity = reader.HydrateOrdered(dataReader);

        return false;
    }
}
