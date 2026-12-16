using System;
using System.Collections.Generic;
using System.Data.Common;
using Torpor.Sessions.Loading;
using Torpor.Sessions.Tracking;
using Torpor.Sql.Binding;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions.Stateless;

/// <summary>
/// Untracked operations that name the entity's identifier type: <c>Get</c> by identifier, batched
/// reference fetches by keys, and unboxed key reading (ADR-0033, Decisions 1 and 5).
/// </summary>
/// <typeparam name="TEntity">The mapped entity.</typeparam>
/// <typeparam name="TId">The mapped identifier type.</typeparam>
internal abstract class UntrackedEntities<TEntity, TId>(AssociationLoaders loaders)
    : UntrackedEntities<TEntity>(loaders),
        IEntityIdentifier<TEntity, TId>
    where TEntity : class
    where TId : notnull, IEquatable<TId>
{
    /// <inheritdoc />
    public abstract TId IdOf(TEntity entity);

    /// <summary>Prepares <c>SelectById</c> (or <c>SelectByIdLocked</c> when locked) with the tenant predicate.</summary>
    public abstract void PrepareSelectById(
        TId id,
        SqlRowLock? rowLock,
        DbCommand command,
        IParameterBinder binder
    );

    /// <summary>Prepares <c>SelectByKeys</c> with an array parameter per key column and the tenant predicate.</summary>
    public abstract void PrepareSelectByKeys(
        IReadOnlyList<TId> keys,
        DbCommand command,
        IParameterBinder binder
    );
}
