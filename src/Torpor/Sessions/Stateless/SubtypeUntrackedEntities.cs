using System;
using System.Collections.Generic;
using System.Data.Common;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions.Stateless;

/// <summary>
/// The untracked reader of a table-per-hierarchy subclass (ADR-0034, §4.1): reads through the
/// root's reader, which hydrates by discriminator after verifying the tenant, and refuses a row of
/// another type with <see cref="WrongClassException"/> instead of returning it. A collection of the
/// subclass also selects by <paramref name="discriminator"/>, so its siblings' rows stay out.
/// </summary>
/// <typeparam name="TRoot">The mapped root entity type.</typeparam>
/// <typeparam name="TSub">The subclass entity type.</typeparam>
/// <typeparam name="TId">The identifier type of the hierarchy.</typeparam>
internal sealed class SubtypeUntrackedEntities<TRoot, TSub, TId>(
    UntrackedEntities<TRoot, TId> root,
    DiscriminatorFilter? discriminator
) : UntrackedEntities<TSub, TId>(root.Loaders)
    where TRoot : class
    where TSub : class, TRoot
    where TId : notnull, IEquatable<TId>
{
    public override TSub Hydrate(DbDataReader reader, ColumnMap columns) =>
        Subtype(root.Hydrate(reader, columns));

    public override TSub HydrateOrdered(DbDataReader reader) =>
        Subtype(root.HydrateOrdered(reader));

    public override void BindTenant(ParameterSink sink) => root.BindTenant(sink);

    // A collection of a subclass registered without a filter is refused when the factory is created.
    public override void BindScope(ParameterSink sink)
    {
        if (discriminator is null)
        {
            root.BindScope(sink);

            return;
        }

        discriminator.BindScope(sink, root);
    }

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

    private TSub Subtype(TRoot entity) =>
        entity as TSub
        ?? throw new WrongClassException(
            typeof(TRoot),
            typeof(TSub),
            root.IdOf(entity),
            entity.GetType()
        );
}
