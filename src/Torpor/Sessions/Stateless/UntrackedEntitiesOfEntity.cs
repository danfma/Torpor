using System;
using System.Collections.Generic;
using System.Data.Common;
using Torpor.Sessions.Loading;
using Torpor.Sessions.Tracking;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions.Stateless;

/// <summary>
/// Per-entity-type untracked reader closed over <typeparamref name="TPersistence"/> and
/// <typeparamref name="TOwnership"/> (ADR-0033, Decision 5), so hydration, refresh, key reading, and
/// statement binding resolve statically with zero tracking, zero snapshots, and zero generic virtual
/// calls.
/// </summary>
internal sealed class UntrackedEntities<TEntity, TId, TSnapshot, TPersistence, TOwnership>(
    EntityStatements statements,
    AssociationLoaders loaders,
    TOwnership ownership
) : UntrackedEntities<TEntity, TId>(loaders)
    where TEntity : class
    where TId : notnull, IEquatable<TId>
    where TSnapshot : struct
    where TPersistence : IEntityPersistence<TEntity, TId, TSnapshot>
    where TOwnership : struct, IEntityOwnership<TEntity>
{
    public override TEntity Hydrate(DbDataReader reader, ColumnMap columns) =>
        HydrateRow(reader, columns);

    public override TEntity HydrateOrdered(DbDataReader reader) =>
        HydrateRow(reader, default(OrderedColumns));

    public override void BindTenant(ParameterSink sink) => ownership.Bind(sink);

    public override TId IdOf(TEntity entity) => TPersistence.IdOf(entity);

    public override object IdentifierOf(TEntity entity) => TPersistence.IdOf(entity);

    public override void PrepareSelectById(
        TId id,
        SqlRowLock? rowLock,
        DbCommand command,
        IParameterBinder binder
    )
    {
        command.CommandText = rowLock is { } locked
            ? statements.SelectByIdLocked(locked)
            : statements.SelectById;
        var sink = new ParameterSink(command.Parameters, binder);

        TPersistence.BindId(id, sink);
        ownership.Bind(sink);
    }

    public override void PrepareSelectByKeys(
        IReadOnlyList<TId> keys,
        DbCommand command,
        IParameterBinder binder
    )
    {
        // SelectByKeys reads a composite key through one array parameter per leaf column.
        var collector = new KeyCollector(binder, TPersistence.Shape.KeyOrdinals.Length);

        foreach (var key in keys)
        {
            TPersistence.BindId(key, collector.Sink());
            collector.EndKey();
        }

        command.CommandText = statements.SelectByKeys;
        collector.BindArray(command.Parameters);
        ownership.Bind(new ParameterSink(command.Parameters, binder));
    }

    public override void PrepareRefresh(
        TEntity entity,
        SqlRowLock? rowLock,
        DbCommand command,
        IParameterBinder binder
    ) => PrepareSelectById(TPersistence.IdOf(entity), rowLock, command, binder);

    public override void RefreshRow(TEntity entity, DbDataReader reader)
    {
        var columns = default(OrderedColumns);

        ownership.VerifyRow(reader, columns);
        TPersistence.Refresh(entity, reader, columns);
    }

    private TEntity HydrateRow<TColumns>(DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap
    {
        ownership.VerifyRow(reader, columns);

        var id = TPersistence.ReadId(reader, columns) ?? throw NullKey();
        var entity = TPersistence.Hydrate(reader, columns, id);

        TPersistence.AttachLoaders(entity, Loaders, EntityOrigin.Loaded);

        return entity;
    }

    private static InvalidOperationException NullKey() =>
        new(
            $"The key of a '{typeof(TEntity).FullName}' row was read as null by '{typeof(TPersistence).FullName}'."
        );
}
