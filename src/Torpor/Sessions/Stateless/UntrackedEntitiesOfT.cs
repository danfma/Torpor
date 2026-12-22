using System;
using System.Data.Common;
using Torpor.Sessions.Loading;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sessions.Queries;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions.Stateless;

/// <summary>
/// Untracked entity operations without naming the identifier or persistence types: hydration from
/// native SQL or shape-ordered queries, tenant parameter binding, and <c>Refresh</c> preparation
/// (ADR-0033, Decisions 1 and 5).
/// </summary>
/// <typeparam name="TEntity">The mapped entity.</typeparam>
internal abstract class UntrackedEntities<TEntity>(AssociationLoaders loaders)
    : UntrackedEntities,
        ITenantBinder,
        ICollectionScopeBinder
    where TEntity : class
{
    /// <summary>Gets the stateless collection loaders attached to every hydrated instance.</summary>
    public AssociationLoaders Loaders { get; } = loaders;

    /// <summary>Hydrates an untracked entity from a native SQL reader mapped by <paramref name="columns"/>.</summary>
    public abstract TEntity Hydrate(DbDataReader reader, ColumnMap columns);

    /// <summary>Hydrates an untracked entity from a query whose columns are in shape order.</summary>
    public abstract TEntity HydrateOrdered(DbDataReader reader);

    /// <inheritdoc />
    public abstract void BindTenant(ParameterSink sink);

    /// <summary>
    /// Binds what follows the key in a select of a collection of this type: the tenant, and for a
    /// subclass of a hierarchy its discriminator values before it.
    /// </summary>
    public virtual void BindScope(ParameterSink sink) => BindTenant(sink);

    /// <summary>Prepares <c>SELECT</c> (with optional row lock) for <c>Refresh</c> by the entity's identifier.</summary>
    public abstract void PrepareRefresh(
        TEntity entity,
        SqlRowLock? rowLock,
        DbCommand command,
        IParameterBinder binder
    );

    /// <summary>Overwrites <paramref name="entity"/>'s non-key members and clears loaded references from the row.</summary>
    public abstract void RefreshRow(TEntity entity, DbDataReader reader);

    /// <summary>Gets the boxed identifier of <paramref name="entity"/> for diagnostic messages.</summary>
    public abstract object IdentifierOf(TEntity entity);

    /// <summary>Tells whether two untracked instances carry the same mapped identifier.</summary>
    public abstract bool HasSameIdentity(TEntity first, TEntity second);
}
