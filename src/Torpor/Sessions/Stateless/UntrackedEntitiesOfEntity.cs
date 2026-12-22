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
    private readonly EntityReader<TEntity, TId, TSnapshot, TPersistence, TOwnership> _reader = new(
        statements,
        ownership
    );

    public override TEntity Hydrate(DbDataReader reader, ColumnMap columns) =>
        HydrateRow(reader, columns);

    public override TEntity HydrateOrdered(DbDataReader reader) =>
        HydrateRow(reader, default(OrderedColumns));

    public override void BindTenant(ParameterSink sink) => _reader.BindTenant(sink);

    public override TId IdOf(TEntity entity) => TPersistence.IdOf(entity);

    public override object IdentifierOf(TEntity entity) => TPersistence.IdOf(entity);

    public override bool HasSameIdentity(TEntity first, TEntity second) =>
        EqualityComparer<TId>.Default.Equals(TPersistence.IdOf(first), TPersistence.IdOf(second));

    public override void PrepareSelectById(
        TId id,
        SqlRowLock? rowLock,
        DbCommand command,
        IParameterBinder binder
    ) => _reader.PrepareById(id, rowLock, command, binder);

    public override void PrepareSelectByKeys(
        IReadOnlyList<TId> keys,
        DbCommand command,
        IParameterBinder binder
    ) => _reader.PrepareByKeys(keys, command, binder);

    public override void PrepareRefresh(
        TEntity entity,
        SqlRowLock? rowLock,
        DbCommand command,
        IParameterBinder binder
    ) => _reader.PrepareById(TPersistence.IdOf(entity), rowLock, command, binder);

    public override void RefreshRow(TEntity entity, DbDataReader reader)
    {
        var columns = default(OrderedColumns);

        _reader.VerifyRow(reader, columns);
        TPersistence.Refresh(entity, reader, columns);
    }

    // Generic over the column map, so only non-generic methods may call it: reached through a generic
    // virtual call it would resolve the persistence's members at run time, which crashes under Native
    // AOT (TrackerRowDispatchTests checks its callers).
    private TEntity HydrateRow<TColumns>(DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap
    {
        var id = _reader.ReadVerifiedId(reader, columns);
        var entity = TPersistence.Hydrate(reader, columns, id);

        TPersistence.AttachLoaders(entity, Loaders, EntityOrigin.Loaded);

        return entity;
    }
}
