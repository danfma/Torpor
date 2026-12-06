using System.Data;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Tracking;

namespace Torpor.Sessions.Queries;

/// <summary>
/// An entity query outside an explicit transaction, whose new entities are staged (ADR-0006,
/// Decision 9, "Entity rows are staged"): it owns the call's staging set on the tracker. It opens
/// the set, then reads the rows inside a <c>try</c> whose catch drops the set; its
/// <see cref="Complete"/> step publishes it once the whole call succeeded, after the implicit
/// commit and <c>AcceptWrites()</c> when there was one.
/// </summary>
/// <remarks>
/// <para>
/// The open sits before the <c>try</c>, never inside it: a nested query of the same entity type,
/// started by a converter while the rows are read, fails at its own open and never drops the outer
/// set; only the outer call drops it. A failed open never executes the command, so it disposes it.
/// </para>
/// <para>
/// A commit that fails after the rows were read is not followed by <see cref="Complete"/>: its
/// outcome is unknown, so the session discards itself, and the set, never published, goes with it.
/// </para>
/// <para>
/// It keeps no state of its own (the set lives on the tracker), so the copies the run sequence
/// makes need no care.
/// </para>
/// </remarks>
/// <typeparam name="TEntity">The entity type.</typeparam>
/// <typeparam name="TResult">The result of the materializer.</typeparam>
/// <typeparam name="TMaterializer">The materializer of the result's cardinality.</typeparam>
internal readonly struct StagedRows<TEntity, TResult, TMaterializer> : IQueryStatement<TResult>
    where TEntity : class
    where TMaterializer : struct, IEntityMaterializer<TEntity, TResult>
{
    private readonly EntityTracker<TEntity> _tracker;
    private readonly MaterializedRows<TResult, TMaterializer> _rows;

    /// <summary>Creates the statement over the materializer's own tracker.</summary>
    /// <param name="materializer">The materializer; each execution works on its own copy.</param>
    /// <param name="behavior">The behaviour of the reader.</param>
    public StagedRows(TMaterializer materializer, CommandBehavior behavior)
    {
        _tracker = materializer.Tracker;
        _rows = new MaterializedRows<TResult, TMaterializer>(materializer, behavior);
    }

    public bool CompletesOnSuccess => true;

    public TResult Execute(QueryCommand command)
    {
        OpenOrAbandon(command);

        try
        {
            return _rows.Execute(command);
        }
        catch
        {
            _tracker.DropStaged();

            throw;
        }
    }

    public ValueTask<TResult> ExecuteAsync(
        QueryCommand command,
        CancellationToken cancellationToken
    )
    {
        OpenOrAbandon(command);

        var rows = StartOrDrop(command, cancellationToken);

        return rows.IsCompletedSuccessfully ? rows : DropOnFailureAsync(rows, _tracker);
    }

    public void Complete(TResult result) => _tracker.PublishStaged();

    /// <summary>Opens the staging set; a failed open disposes the command it will never execute.</summary>
    private void OpenOrAbandon(QueryCommand command)
    {
        try
        {
            _tracker.OpenStaging();
        }
        catch
        {
            command.Abandon();

            throw;
        }
    }

    /// <summary>Starts reading the rows; a synchronous failure drops the set before it propagates.</summary>
    private ValueTask<TResult> StartOrDrop(
        QueryCommand command,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return _rows.ExecuteAsync(command, cancellationToken);
        }
        catch
        {
            _tracker.DropStaged();

            throw;
        }
    }

    /// <summary>Awaits rows that did not complete synchronously, dropping the set when they fail.</summary>
    private static async ValueTask<TResult> DropOnFailureAsync(
        ValueTask<TResult> rows,
        EntityTracker<TEntity> tracker
    )
    {
        try
        {
            return await rows.ConfigureAwait(false);
        }
        catch
        {
            tracker.DropStaged();

            throw;
        }
    }
}
