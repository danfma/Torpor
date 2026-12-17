using System.Data.Common;
using Torpor.Sessions.Queries;
using Torpor.Sessions.Tracking;
using Torpor.Sql;

namespace Torpor.Sessions.Stateless;

/// <summary>
/// Native SQL entity rows for a stateless session (ADR-0033, Decision 5): resolves the header's
/// column map before the first row and hydrates each row through <see cref="UntrackedEntities{TEntity}"/>
/// without tracking, snapshots, staging, or read-only modes.
/// </summary>
internal struct UntrackedRows<TEntity>(
    UntrackedEntities<TEntity> reader,
    EntityColumnMapCache columnMaps,
    string commandText
) : ISqlEntityRows<TEntity>
    where TEntity : class
{
    private ColumnMap _columns;

    public readonly IEntityStaging Staging => NoStaging.Instance;

    public void Stage(bool staged) { }

    public void Prepare(bool staged, bool? readOnly) { }

    public void Begin(DbDataReader dataReader) =>
        _columns = columnMaps.For(commandText, dataReader);

    public readonly TEntity Read(DbDataReader dataReader) => reader.Hydrate(dataReader, _columns);

    public readonly bool IsSameEntity(TEntity first, TEntity candidate) =>
        reader.HasSameIdentity(first, candidate);

    public readonly void End() { }
}
