using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using Torpor.Sessions.Joins;
using Torpor.Sessions.Loading;
using Torpor.Sql.Binding;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions.Tracking;

/// <summary>The per-session state of one entity type, as <c>Get</c> sees it.</summary>
/// <typeparam name="TEntity">The entity type.</typeparam>
/// <typeparam name="TId">The identifier type.</typeparam>
internal abstract class EntityTracker<TEntity, TId>
    : EntityTracker<TEntity>,
        IEntityIdentifier<TEntity, TId>
    where TEntity : class
    where TId : notnull, IEquatable<TId>
{
    protected EntityTracker(int flushRank)
        : base(flushRank) { }

    /// <summary>Looks an identifier up in the identity map, as <c>Get</c> does.</summary>
    /// <remarks>
    /// A read-only loaded hit is promoted when the call's mode promotes; one marked for deletion
    /// answers <see langword="null"/> and promotes nothing (ADR-0032, Decision 5).
    /// </remarks>
    /// <param name="id">The identifier.</param>
    /// <param name="mode">How the call tracks what it reads.</param>
    /// <param name="entity">
    /// The tracked entity; <see langword="null"/> when the identifier is not tracked, or its entity
    /// is marked for deletion.
    /// </param>
    /// <returns>
    /// <see langword="true"/> if the identifier is tracked, even as removed: then <c>Get</c> answers
    /// <see langword="null"/> without asking the database.
    /// </returns>
    /// <exception cref="TenantMismatchException">A promoted instance belongs to another tenant; it stays read-only.</exception>
    public abstract bool TryFind(TId id, ReadMode mode, out TEntity? entity);

    /// <summary>
    /// Looks an identifier up in the identity map and promotes nothing: a locked <c>Get</c> finds
    /// its instance before the lock and promotes it once the lock has verified the row (ADR-0032,
    /// Decision 5).
    /// </summary>
    /// <param name="id">The identifier.</param>
    /// <param name="entity">
    /// The tracked entity; <see langword="null"/> when the identifier is not tracked, or its entity
    /// is marked for deletion.
    /// </param>
    /// <returns><see langword="true"/> if the identifier is tracked, even as removed.</returns>
    public abstract bool TryFind(TId id, out TEntity? entity);

    /// <summary>
    /// Finds an entity a statement of the call in progress staged and that is not tracked yet
    /// (ADR-0022, Decision 4): a second reference to the same target type in one call asks only for
    /// the keys the first did not answer.
    /// </summary>
    /// <param name="id">The identifier.</param>
    /// <param name="entity">The staged entity, when found.</param>
    /// <returns><see langword="true"/> when the open staging holds the identifier.</returns>
    public abstract bool TryFindStaged(TId id, [MaybeNullWhen(false)] out TEntity entity);

    /// <summary>Reads the identifier of an entity as its type, without boxing it.</summary>
    /// <param name="entity">The entity.</param>
    /// <returns>Its mapped identifier.</returns>
    public abstract TId IdOf(TEntity entity);

    /// <summary>Binds an identifier of the entity, as its key columns take it.</summary>
    public abstract void BindKey(TId id, ParameterSink sink);

    public override OwningJoin<TEntity> CreateJoin() => new OwningJoin<TEntity, TId>(IdOf, BindKey);

    /// <summary>Writes the statement and key parameters that load one row into a command.</summary>
    /// <param name="id">The identifier.</param>
    /// <param name="command">A new command with no parameters.</param>
    /// <param name="binder">The binder of the command's driver.</param>
    public abstract void PrepareSelectById(TId id, DbCommand command, IParameterBinder binder);

    /// <summary>
    /// Writes the statement that loads the rows of several keys, the keys as one array parameter and
    /// the tenant after it (ADR-0022, Decision 4), into a command.
    /// </summary>
    /// <param name="keys">The distinct keys, in the order their rows are asked for.</param>
    /// <param name="command">A new command with no parameters.</param>
    /// <param name="binder">The binder of the command's driver.</param>
    public abstract void PrepareSelectByKeys(
        IReadOnlyList<TId> keys,
        DbCommand command,
        IParameterBinder binder
    );

    /// <summary>Writes the statement and key parameters that load one row and lock it (ADR-0020) into a command.</summary>
    /// <param name="id">The identifier.</param>
    /// <param name="rowLock">The lock to take.</param>
    /// <param name="command">A new command with no parameters.</param>
    /// <param name="binder">The binder of the command's driver.</param>
    public abstract void PrepareSelectByIdLocked(
        TId id,
        SqlRowLock rowLock,
        DbCommand command,
        IParameterBinder binder
    );

    /// <summary>
    /// Turns the row read for <paramref name="requestedId"/>, which missed the identity map, into a
    /// tracked entity. The key is read once. When it differs from <paramref name="requestedId"/>
    /// (a non-binary collation matched <c>"ABC"</c> to the row <c>"abc"</c>), the row's own
    /// identifier may be tracked: the tracked instance wins and nothing is hydrated, so the identity
    /// map never holds two instances of one row.
    /// </summary>
    /// <remarks>
    /// It assumes the caller has just probed <paramref name="requestedId"/> and missed it, as
    /// <c>Get</c> does, so a row whose key equals it is never probed again. It is the get-by-id path
    /// only: a query, which has probed nothing, must not reuse it. The map compares keys with
    /// <see cref="EqualityComparer{T}.Default"/>, not with the database's collation, so an entity
    /// added as <c>"ABC"</c> and a row loaded as <c>"abc"</c> remain two instances.
    /// </remarks>
    /// <param name="reader">The reader positioned on the row.</param>
    /// <param name="requestedId">The identifier the row was selected by, already missed.</param>
    /// <param name="mode">How the call tracks what it reads (ADR-0032, Decision 3).</param>
    /// <returns>
    /// The tracked entity; <see langword="null"/> when the row's own identifier is tracked and
    /// marked for deletion, because <c>Get</c> never returns a removed entity.
    /// </returns>
    /// <exception cref="InvalidOperationException">The row's key reads as null.</exception>
    public abstract TEntity? Load(DbDataReader reader, TId requestedId, ReadMode mode);

    /// <summary>
    /// <see cref="Load(DbDataReader, TId, ReadMode)"/> for a row read with a lock (ADR-0020, Decision 3). When the row's own
    /// identifier is tracked as loaded, the row is locked already and is never hydrated again, so
    /// its version is compared with the tracked entity's.
    /// </summary>
    /// <param name="reader">The reader positioned on the row.</param>
    /// <param name="requestedId">The identifier the row was selected by, already missed.</param>
    /// <param name="mode">How the call tracks what it reads (ADR-0032, Decision 3).</param>
    /// <returns>The tracked entity; <see langword="null"/> when the row's own identifier is marked for deletion.</returns>
    /// <exception cref="InvalidOperationException">The row's key reads as null.</exception>
    /// <exception cref="StaleObjectStateException">The row's own identifier is tracked as loaded with another version.</exception>
    public abstract TEntity? LoadLocked(DbDataReader reader, TId requestedId, ReadMode mode);
}
