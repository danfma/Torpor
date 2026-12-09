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
    /// Ends the reading, once the reader closed and before the materializer hands out its result: a
    /// source that verifies its rows while it reads them
    /// (<see cref="VersionCheckedRows{TEntity}"/>) throws here; any other does nothing.
    /// </summary>
    void End();
}
