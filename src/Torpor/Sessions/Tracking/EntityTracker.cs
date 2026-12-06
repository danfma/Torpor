using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using Torpor.Sql;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Tracking;

/// <summary>
/// The per-session state of one entity type, as the flush sees it: a CPU-only core that finds the
/// pending writes and prepares their commands, so the sync and async flushes differ only in how
/// they execute them.
/// </summary>
/// <remarks>
/// A flush calls <see cref="NextWrite"/> and <see cref="PrepareWrite"/> for each pending write,
/// executes it (alone, or in one batch with the others), and then calls
/// <see cref="AcceptWrites"/> once every write succeeded, or <see cref="RejectWrites"/> if one
/// failed, so the same changes are written by the next flush.
/// After the first write, it calls <see cref="HasWrite"/> to learn, before executing anything,
/// whether that write is the only one.
/// </remarks>
internal abstract class EntityTracker
{
    /// <summary>Finds the next entry that needs a write and marks it as being written.</summary>
    /// <param name="start">The entry index to start from.</param>
    /// <returns>The write, or <c>default</c> when no entry at or after <paramref name="start"/> needs one.</returns>
    public abstract PendingWrite NextWrite(int start);

    /// <summary>Tells whether an entry needs a write, without marking it.</summary>
    /// <param name="start">The entry index to start from.</param>
    /// <returns><see langword="true"/> if an entry at or after <paramref name="start"/> needs a write.</returns>
    public abstract bool HasWrite(int start);

    /// <summary>
    /// Binds the parameters of a pending write and returns its statement, for a command or for one
    /// command of a batch alike.
    /// </summary>
    /// <param name="write">The write <see cref="NextWrite"/> returned.</param>
    /// <param name="parameters">The parameters of a new command, still empty.</param>
    /// <param name="binder">The binder of the command's driver.</param>
    /// <returns>The statement, to set as the command's text.</returns>
    public abstract string PrepareWrite(
        in PendingWrite write,
        DbParameterCollection parameters,
        IParameterBinder binder
    );

    /// <summary>Re-captures the snapshot of every entry the flush wrote.</summary>
    public abstract void AcceptWrites();

    /// <summary>Returns every entry the failed flush wrote to the state it had before.</summary>
    public abstract void RejectWrites();
}

/// <summary>The per-session state of one entity type, as <c>Add</c> sees it.</summary>
/// <typeparam name="TEntity">The entity type.</typeparam>
internal abstract class EntityTracker<TEntity> : EntityTracker
    where TEntity : class
{
    /// <summary>Tracks an entity for insert. Adding the instance already tracked does nothing.</summary>
    /// <param name="entity">The entity.</param>
    /// <exception cref="InvalidOperationException">Another instance with the same identifier is tracked.</exception>
    public abstract void Add(TEntity entity);

    /// <summary>
    /// Turns a query row into an entity (ADR-0006, Decision 8). It reads the key once and probes the
    /// identity map: a tracked row returns the tracked instance and hydrates nothing, so its state is
    /// not overwritten; a miss hydrates the row and tracks it as loaded.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Not generic, unlike the hydrate contract: the closed tracker calls <c>ReadId&lt;ColumnMap&gt;</c>
    /// and <c>Hydrate&lt;ColumnMap&gt;</c>, so a query costs one virtual call per row and no generic
    /// virtual dispatch. It does not reuse <c>Load</c>, which assumes the requested key was just
    /// missed; a query has probed nothing. It is declared here, without the identifier type,
    /// because <c>AddEntity&lt;TEntity&gt;()</c> names only the entity and reaches the tracker
    /// through the session's untyped lookup.
    /// </para>
    /// <para>
    /// Staging (ADR-0006, Decision 9) changes where a miss is tracked, not this signature: the entity
    /// statement's execution opens a staging set on the tracker before its first row, drops it in
    /// its own catch, and publishes it when the call succeeds. While one is open, a miss probes it
    /// before hydrating and is added to it instead of the identity map.
    /// </para>
    /// <para>
    /// A tracked entity is returned in any state (new, loaded, or being written by a flush), as
    /// <c>Get</c>'s identity-map hit returns it. There is no removed state yet; when deletes arrive,
    /// <c>Materialize</c> follows <c>Get</c>'s rule for it.
    /// </para>
    /// </remarks>
    /// <param name="reader">The reader positioned on the row.</param>
    /// <param name="columns">Where each shape column is in the result, resolved for its header.</param>
    /// <param name="added">
    /// <see langword="true"/> when the row created a new entity, whether it was tracked or (once
    /// staging exists) staged; <see langword="false"/> when it returned an entity already tracked
    /// or staged. A stream needs it (Decision 9: a driver failure after a new entity discards the
    /// session), at no extra call. Slice B's staging tests must cover a staged miss reporting
    /// <see langword="true"/> and a staged duplicate reporting <see langword="false"/>.
    /// </param>
    /// <returns>The tracked entity.</returns>
    /// <exception cref="InvalidOperationException">The row's key reads as null.</exception>
    public abstract TEntity Materialize(DbDataReader reader, ColumnMap columns, out bool added);
}

/// <summary>The per-session state of one entity type, as <c>Get</c> sees it.</summary>
/// <typeparam name="TEntity">The entity type.</typeparam>
/// <typeparam name="TId">The identifier type.</typeparam>
internal abstract class EntityTracker<TEntity, TId> : EntityTracker<TEntity>
    where TEntity : class
    where TId : notnull, IEquatable<TId>
{
    /// <summary>Looks an identifier up in the identity map.</summary>
    /// <param name="id">The identifier.</param>
    /// <param name="entity">The tracked entity, when found.</param>
    /// <returns><see langword="true"/> if the identifier is tracked.</returns>
    public abstract bool TryFind(TId id, [MaybeNullWhen(false)] out TEntity entity);

    /// <summary>Writes the statement and key parameters that load one row into a command.</summary>
    /// <param name="id">The identifier.</param>
    /// <param name="command">A new command with no parameters.</param>
    /// <param name="binder">The binder of the command's driver.</param>
    public abstract void PrepareSelectById(TId id, DbCommand command, IParameterBinder binder);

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
    /// <returns>The tracked entity.</returns>
    /// <exception cref="InvalidOperationException">The row's key reads as null.</exception>
    public abstract TEntity Load(DbDataReader reader, TId requestedId);
}

/// <summary>
/// The tracker closed over the generated persistence: every call through
/// <typeparamref name="TPersistence"/> is static, so its loops are monomorphic.
/// </summary>
internal sealed class EntityTracker<TEntity, TId, TSnapshot, TPersistence>
    : EntityTracker<TEntity, TId>
    where TEntity : class
    where TId : notnull, IEquatable<TId>
    where TSnapshot : struct
    where TPersistence : IEntityPersistence<TEntity, TId, TSnapshot>
{
    private readonly EntityStatements _statements;
    private readonly EntityEntryTable<TEntity, TId, TSnapshot> _entries = new();

    private int _pendingWrites;

    public EntityTracker(EntityStatements statements) => _statements = statements;

    public override bool TryFind(TId id, [MaybeNullWhen(false)] out TEntity entity) =>
        _entries.TryFind(id, out entity);

    public override void PrepareSelectById(TId id, DbCommand command, IParameterBinder binder)
    {
        command.CommandText = _statements.SelectById;
        TPersistence.BindId(id, new ParameterSink(command.Parameters, binder));
    }

    public override TEntity Load(DbDataReader reader, TId requestedId)
    {
        var columns = default(OrderedColumns);
        var id = TPersistence.ReadId(reader, columns) ?? throw NullKey();

        // Get already probed requestedId, so only a different key needs a second probe.
        if (
            !EqualityComparer<TId>.Default.Equals(id, requestedId)
            && _entries.TryFind(id, out TEntity? tracked)
        )
        {
            return tracked;
        }

        var entity = TPersistence.Hydrate(reader, columns, id);

        _entries.AddLoaded(id, entity, TPersistence.Capture(entity));

        return entity;
    }

    public override TEntity Materialize(DbDataReader reader, ColumnMap columns, out bool added)
    {
        var id = TPersistence.ReadId(reader, columns) ?? throw NullKey();

        if (_entries.TryFindIndex(id, out var index))
        {
            added = false;

            return _entries.EntityAt(index);
        }

        var entity = TPersistence.Hydrate(reader, columns, id);

        _entries.AddLoaded(id, entity, TPersistence.Capture(entity));
        added = true;

        return entity;
    }

    public override void Add(TEntity entity)
    {
        ArgumentNullException.ThrowIfNull(entity);

        var id = TPersistence.IdOf(entity);

        if (!_entries.TryFindIndex(id, out var index))
        {
            _entries.AddNew(id, entity);

            return;
        }

        if (!ReferenceEquals(_entries.EntityAt(index), entity))
        {
            throw new InvalidOperationException(
                $"Another instance of '{typeof(TEntity).FullName}' with identifier '{id}' is already tracked by this session."
            );
        }
    }

    public override PendingWrite NextWrite(int start)
    {
        for (var index = start; index < _entries.Count; index++)
        {
            if (NeedsWrite(index, out var write))
            {
                Mark(index, StateWhileWriting(write.Kind));

                return write;
            }
        }

        return default;
    }

    public override bool HasWrite(int start)
    {
        for (var index = start; index < _entries.Count; index++)
        {
            if (NeedsWrite(index, out _))
            {
                return true;
            }
        }

        return false;
    }

    public override string PrepareWrite(
        in PendingWrite write,
        DbParameterCollection parameters,
        IParameterBinder binder
    )
    {
        var entity = _entries.EntityAt(write.Index);
        var sink = new ParameterSink(parameters, binder);

        switch (write.Kind)
        {
            case WriteKind.Insert:
                TPersistence.BindInsert(entity, sink);

                return _statements.Insert;
            case WriteKind.Update:
                TPersistence.BindUpdate(entity, write.Changes, sink);

                return _statements.Update(write.Changes);
            default:
                throw new ArgumentOutOfRangeException(
                    nameof(write),
                    write.Kind,
                    "Unknown write kind."
                );
        }
    }

    public override void AcceptWrites()
    {
        for (var index = 0; _pendingWrites > 0 && index < _entries.Count; index++)
        {
            if (_entries.StateAt(index) is EntryState.Inserting or EntryState.Updating)
            {
                _entries.MarkLoaded(index, TPersistence.Capture(_entries.EntityAt(index)));
                _pendingWrites--;
            }
        }
    }

    public override void RejectWrites()
    {
        for (var index = 0; _pendingWrites > 0 && index < _entries.Count; index++)
        {
            var state = _entries.StateAt(index);

            if (state is EntryState.Inserting or EntryState.Updating)
            {
                _entries.SetState(index, StateBefore(state));
                _pendingWrites--;
            }
        }
    }

    /// <summary>
    /// Decides whether an entry needs a write, without marking it: the one decision behind both
    /// <see cref="NextWrite"/> and the lookahead of <see cref="HasWrite"/>, so they cannot diverge.
    /// </summary>
    private bool NeedsWrite(int index, out PendingWrite write)
    {
        switch (_entries.StateAt(index))
        {
            case EntryState.New:
                write = new PendingWrite(index, WriteKind.Insert, default);

                return true;
            case EntryState.Loaded:
                var changes = TPersistence.Changes(
                    _entries.EntityAt(index),
                    in _entries.SnapshotAt(index)
                );

                write = new PendingWrite(index, WriteKind.Update, changes);

                return !changes.IsEmpty;
            default:
                write = default;

                return false;
        }
    }

    private void Mark(int index, EntryState state)
    {
        _entries.SetState(index, state);
        _pendingWrites++;
    }

    /// <summary>
    /// A persistence that is not generated, or a converter that breaks its contract, can return a
    /// null key; the identity map cannot hold one.
    /// </summary>
    private static InvalidOperationException NullKey() =>
        new(
            $"The key of a '{typeof(TEntity).FullName}' row was read as null by '{typeof(TPersistence).FullName}'."
        );

    private static EntryState StateWhileWriting(WriteKind kind) =>
        kind == WriteKind.Insert ? EntryState.Inserting : EntryState.Updating;

    private static EntryState StateBefore(EntryState writing) =>
        writing == EntryState.Inserting ? EntryState.New : EntryState.Loaded;
}
