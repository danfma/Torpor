using System.Data.Common;
using Torpor.Sessions.Tracking;
using Torpor.Sql;

namespace Torpor.Sessions.Queries;

/// <summary>Shape-ordered rows bypass the native SQL text-keyed column-map cache.</summary>
internal struct EntityRows<TEntity, TColumns>(
    EntityTracker<TEntity> tracker,
    TColumns columns,
    bool staged
) : IEntityRows<TEntity>
    where TEntity : class
    where TColumns : struct, IColumnMap
{
    private bool _staged = staged;

    public readonly IEntityStaging Staging => tracker;

    public void Stage(bool stages) => _staged = stages;

    public void Begin(DbDataReader reader) { }

    public readonly TEntity Read(DbDataReader reader) =>
        _staged
            ? tracker.MaterializeStaged(reader, columns, out _)
            : tracker.Materialize(reader, columns, out _);

    public readonly void End() { }
}
