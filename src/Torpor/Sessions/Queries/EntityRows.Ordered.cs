using System.Data.Common;
using Torpor.Sessions.Tracking;
using Torpor.Sql;

namespace Torpor.Sessions.Queries;

/// <summary>Shape-ordered rows bypass the native SQL text-keyed column-map cache.</summary>
internal readonly struct EntityRows<TEntity, TColumns>(
    EntityTracker<TEntity> tracker,
    TColumns columns,
    bool staged
)
    where TEntity : class
    where TColumns : struct, IColumnMap
{
    public IEntityStaging Staging => tracker;

    public TEntity Read(DbDataReader reader) =>
        staged
            ? tracker.MaterializeStaged(reader, columns, out _)
            : tracker.Materialize(reader, columns, out _);
}
