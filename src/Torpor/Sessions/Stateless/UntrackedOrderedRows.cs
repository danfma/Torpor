using System.Data.Common;
using Torpor.Sessions.Queries;
using Torpor.Sessions.Tracking;

namespace Torpor.Sessions.Stateless;

/// <summary>
/// Shape-ordered entity rows for a stateless criteria query or reference fetch (ADR-0033, Decision 5):
/// hydrates each row directly into an untracked entity without an identity map or staging.
/// </summary>
internal readonly struct UntrackedOrderedRows<TEntity>(UntrackedEntities<TEntity> reader)
    : IEntityRows<TEntity>
    where TEntity : class
{
    public IEntityStaging Staging => NoStaging.Instance;

    public void Stage(bool staged) { }

    public void Begin(DbDataReader dataReader) { }

    public TEntity Read(DbDataReader dataReader) => reader.HydrateOrdered(dataReader);

    public bool IsSameEntity(TEntity first, TEntity candidate) =>
        reader.HasSameIdentity(first, candidate);

    public void End() { }
}
