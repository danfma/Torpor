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
}
