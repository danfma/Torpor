using System.Data.Common;
using Torpor.Sessions.Tracking;

namespace Torpor.Sessions.Queries;

/// <summary>A struct row source shared by entity cardinality materializers.</summary>
internal interface IEntityRows<TEntity>
    where TEntity : class
{
    IEntityStaging Staging { get; }

    void Stage(bool staged);

    void Begin(DbDataReader reader);

    TEntity Read(DbDataReader reader);

    /// <summary>
    /// Tells whether <paramref name="candidate"/> represents the same entity as
    /// <paramref name="first"/>: tracked row sources compare references, while untracked row
    /// sources compare mapped identifiers (ADR-0033, Decision 5).
    /// </summary>
    bool IsSameEntity(TEntity first, TEntity candidate);

    /// <summary>
    /// Ends the reading, before the materializer hands out its result: a source that verifies its
    /// rows while it reads them (<see cref="VersionCheckedRows{TEntity}"/>) throws here; any other
    /// does nothing. Normally called once the reader closed; a materializer that stops early (a
    /// second row of a unique result) calls it with the reader still open, so an implementation
    /// must not run a statement here.
    /// </summary>
    void End();
}
