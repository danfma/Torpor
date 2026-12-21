using System;
using System.Data.Common;
using Torpor.Conversion;
using Torpor.Sessions.Tracking;
using Torpor.Sql;

namespace Torpor.Sessions.Queries;

/// <summary>
/// How an entity query turns its rows into entities (ADR-0006, Decisions 8 and 12, the entity row
/// reader): <see cref="Begin"/> takes the result's column map from the entity's cache, once per
/// execution and before the first row, so an empty result is validated too; <see cref="Read"/>
/// hands each row to the session's tracker of <typeparamref name="TEntity"/>: through
/// <c>MaterializeStaged</c> for a call that owns a staging set (<see cref="Staged"/>), through
/// <c>Materialize</c> otherwise, so whether a row stages is the reading call's choice (ADR-0006,
/// Decision 9). The rows carry the call's <see cref="ReadMode"/>, resolved once when the rows are
/// made (ADR-0032, Decision 3).
/// </summary>
/// <remarks>
/// A mutable struct held by each entity materializer, so the column map it begins with stays in
/// that materializer's copy for the execution.
/// </remarks>
/// <typeparam name="TEntity">The entity type.</typeparam>
internal struct EntityRows<TEntity> : ISqlEntityRows<TEntity>
    where TEntity : class
{
    private readonly EntityTracker<TEntity> _tracker;
    private readonly EntityColumnMapCache _columnMaps;
    private readonly string _commandText;
    private readonly EntityRefresh _refresh;
    private readonly IReadModeSource? _readModes;

    private ColumnMap _columns;
    private bool _staged;
    private ReadMode _mode;

    /// <summary>Prepares the rows of one command whose read mode is already resolved.</summary>
    /// <param name="tracker">The session's tracker of the entity.</param>
    /// <param name="columnMaps">The entity's column maps, shared by the factory's sessions.</param>
    /// <param name="commandText">The command's text, the key of its column map.</param>
    /// <param name="mode">How the call tracks the entities it reads.</param>
    public EntityRows(
        EntityTracker<TEntity> tracker,
        EntityColumnMapCache columnMaps,
        string commandText,
        ReadMode mode
    )
        : this(
            tracker,
            columnMaps,
            commandText,
            staged: false,
            EntityRefresh.None,
            mode,
            readModes: null
        ) { }

    /// <summary>
    /// Prepares the rows of one native SQL query whose read mode is resolved when it executes
    /// (ADR-0032, Decisions 1 and 3).
    /// </summary>
    /// <param name="tracker">The session's tracker of the entity.</param>
    /// <param name="columnMaps">The entity's column maps, shared by the factory's sessions.</param>
    /// <param name="commandText">The command's text, the key of its column map.</param>
    /// <param name="readModes">Resolves the query's read mode when <see cref="ISqlEntityRows{TEntity}.Prepare"/> runs.</param>
    public EntityRows(
        EntityTracker<TEntity> tracker,
        EntityColumnMapCache columnMaps,
        string commandText,
        IReadModeSource readModes
    )
        : this(
            tracker,
            columnMaps,
            commandText,
            staged: false,
            EntityRefresh.None,
            ReadMode.NoPromotion,
            readModes
        ) { }

    private EntityRows(
        EntityTracker<TEntity> tracker,
        EntityColumnMapCache columnMaps,
        string commandText,
        bool staged,
        EntityRefresh refresh,
        ReadMode mode,
        IReadModeSource? readModes
    )
    {
        _tracker = tracker;
        _columnMaps = columnMaps;
        _commandText = commandText;
        _staged = staged;
        _refresh = refresh;
        _mode = mode;
        _readModes = readModes;
    }

    /// <summary>Gets the staging protocol of the entity's tracker, which holds the call's set.</summary>
    public readonly IEntityStaging Staging => _tracker.StagingTarget;

    public void Stage(bool staged) => _staged = staged;

    void ISqlEntityRows<TEntity>.Prepare(bool staged, bool? readOnly)
    {
        _staged = staged;

        _mode = (
            _readModes
            ?? throw new InvalidOperationException(
                "EntityRows.Prepare requires rows constructed with an IReadModeSource."
            )
        ).ExplicitReadMode(readOnly);
    }

    /// <summary>
    /// The same rows, read by the call that owns the tracker's staging set when
    /// <paramref name="staged"/>, or joined to the identity map as read otherwise.
    /// </summary>
    /// <param name="staged">Whether the reading call stages its new entities.</param>
    /// <returns>The rows of that call.</returns>
    public readonly EntityRows<TEntity> Staged(bool staged) =>
        new(_tracker, _columnMaps, _commandText, staged, _refresh, _mode, _readModes);

    /// <summary>
    /// The same rows, refreshing the tracked entities they find as <paramref name="refresh"/> says
    /// (ADR-0023, Amendment 2).
    /// </summary>
    /// <param name="refresh">What a tracked row does to its entity.</param>
    /// <returns>The rows of that call.</returns>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="refresh"/> is <see cref="EntityRefresh.Version"/> and the entity has no version column.
    /// </exception>
    public readonly EntityRows<TEntity> Refreshing(EntityRefresh refresh)
    {
        if (refresh == EntityRefresh.None)
        {
            return this;
        }

        if (refresh == EntityRefresh.Version && !_tracker.IsVersioned)
        {
            throw new InvalidOperationException(
                $"EntityRefresh.Version needs a version column, and {TypeNames.Of<TEntity>()} has none; use EntityRefresh.Full or EntityRefresh.None."
            );
        }

        return new EntityRows<TEntity>(
            _tracker,
            _columnMaps,
            _commandText,
            _staged,
            refresh,
            _mode,
            _readModes
        );
    }

    /// <summary>Takes the column map of the result's header, before the first row.</summary>
    /// <param name="reader">The reader, not positioned on a row yet.</param>
    /// <exception cref="System.InvalidOperationException">A mapped column is missing or ambiguous.</exception>
    public void Begin(DbDataReader reader) => _columns = _columnMaps.For(_commandText, reader);

    /// <summary>Turns the current row into the tracked, staged or new entity.</summary>
    /// <param name="reader">The reader, positioned on a row.</param>
    /// <returns>The entity.</returns>
    public readonly TEntity Read(DbDataReader reader) =>
        _staged
            ? _tracker.MaterializeStaged(reader, _columns, _refresh, _mode, out _)
            : _tracker.Materialize(reader, _columns, _refresh, _mode, out _);

    public readonly bool IsSameEntity(TEntity first, TEntity candidate) =>
        ReferenceEquals(first, candidate);

    /// <summary>Does nothing: these rows verify nothing after they are read.</summary>
    public readonly void End() { }
}
