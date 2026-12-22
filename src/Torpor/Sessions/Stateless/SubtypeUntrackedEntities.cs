using System;
using System.Collections.Generic;
using System.Data.Common;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions.Stateless;

/// <summary>
/// The type-invariant adapter a stateless session reads a table-per-hierarchy subclass through
/// (ADR-0034, Sections 4.1 and 5): the root's reader does the work, and a row of a class outside the
/// subclass's subtree is a <see cref="WrongClassException"/>, never an instance.
/// </summary>
internal sealed class SubtypeUntrackedEntities<TRoot, TSub, TId>(UntrackedEntities<TRoot, TId> root)
    : UntrackedEntities<TSub, TId>(root.Loaders)
    where TRoot : class
    where TSub : class, TRoot
    where TId : notnull, IEquatable<TId>
{
    public override TSub Hydrate(DbDataReader reader, ColumnMap columns) =>
        Require(root.Hydrate(reader, columns));

    public override TSub HydrateOrdered(DbDataReader reader) =>
        Require(root.HydrateOrdered(reader));

    public override void BindTenant(ParameterSink sink) => root.BindTenant(sink);

    public override TId IdOf(TSub entity) => root.IdOf(entity);

    public override object IdentifierOf(TSub entity) => root.IdentifierOf(entity);

    public override bool HasSameIdentity(TSub first, TSub second) =>
        root.HasSameIdentity(first, second);

    public override void PrepareSelectById(
        TId id,
        SqlRowLock? rowLock,
        DbCommand command,
        IParameterBinder binder
    ) => root.PrepareSelectById(id, rowLock, command, binder);

    public override void PrepareSelectByKeys(
        IReadOnlyList<TId> keys,
        DbCommand command,
        IParameterBinder binder
    ) => root.PrepareSelectByKeys(keys, command, binder);

    public override void PrepareRefresh(
        TSub entity,
        SqlRowLock? rowLock,
        DbCommand command,
        IParameterBinder binder
    ) => root.PrepareRefresh(entity, rowLock, command, binder);

    public override void RefreshRow(TSub entity, DbDataReader reader) =>
        root.RefreshRow(entity, reader);

    private TSub Require(TRoot entity) =>
        entity as TSub
        ?? throw new WrongClassException(
            typeof(TRoot),
            typeof(TSub),
            root.IdOf(entity),
            entity.GetType()
        );
}
