using System.Data.Common;
using Torpor.Sessions.Tracking;
using Torpor.Sql;

namespace Torpor.Sessions.Queries;

/// <summary>
/// Shape-ordered rows bypass the native SQL text-keyed column-map cache; they carry the call's
/// <see cref="ReadMode"/> as <see cref="EntityRows{TEntity}"/> does (ADR-0032, Decision 3).
/// </summary>
internal struct EntityRows<TEntity, TColumns>(
    EntityTracker<TEntity> tracker,
    TColumns columns,
    bool staged,
    ReadMode mode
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
            ? tracker.MaterializeStaged(reader, columns, EntityRefresh.None, mode, out _)
            : tracker.Materialize(reader, columns, EntityRefresh.None, mode, out _);

    public readonly bool IsSameEntity(TEntity first, TEntity candidate) =>
        ReferenceEquals(first, candidate);

    public readonly void End() { }
}
