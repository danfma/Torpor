using System.Collections.Generic;
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Loading;
using Torpor.Sessions.Tracking;

namespace Torpor.Sessions.Queries;

/// <summary>
/// A criteria with fetches as one statement of <see cref="QueryRun"/> (ADR-0017, Decision 5): it
/// reads the parents, closes their reader, then runs one statement per fetched association on the
/// same connection and transaction. Its <see cref="Complete"/> publishes the call's staging and
/// fills the fetched collections, so a failure anywhere tracks nothing outside an explicit
/// transaction and initializes no collection in or out of one.
/// </summary>
/// <remarks>
/// <see cref="QueryRun"/> runs the flush once, before the parents, and commits the implicit
/// transaction it began after the last fetch statement. The struct keeps no mutable state of its own
/// (the staging and the fetches are reference types), so the copies the run sequence makes need no care.
/// </remarks>
/// <typeparam name="TEntity">The parent entity.</typeparam>
/// <typeparam name="TResult">The result: a list of parents or one parent.</typeparam>
/// <typeparam name="TMaterializer">The materializer of the parents' rows.</typeparam>
internal readonly struct FetchingEntityQuery<TEntity, TResult, TMaterializer>
    : IQueryStatement<TResult>
    where TEntity : class
    where TMaterializer : struct, IEntityMaterializer<TResult>
{
    private readonly MaterializedRows<TResult, TMaterializer> _rows;
    private readonly IEntityStaging _parents;
    private readonly CallStaging? _staging;
    private readonly CollectionFetch[] _fetches;

    /// <param name="materializer">The parents' materializer, built to stage when <paramref name="staging"/> is set.</param>
    /// <param name="staging">The call's staging outside an explicit transaction; otherwise <see langword="null"/>.</param>
    /// <param name="fetches">The fetches of this call, in call order.</param>
    public FetchingEntityQuery(
        TMaterializer materializer,
        CallStaging? staging,
        CollectionFetch[] fetches
    )
    {
        _rows = new MaterializedRows<TResult, TMaterializer>(materializer, CommandBehavior.Default);
        _parents = materializer.Staging;
        _staging = staging;
        _fetches = fetches;
    }

    public bool CompletesOnSuccess => true;

    public TResult Execute(QueryCommand command)
    {
        OpenOrAbandon(command);

        try
        {
            var result = _rows.Execute(command);
            var parents = ParentsOf(result);

            foreach (var fetch in _fetches)
            {
                fetch.Execute(parents, _staging);
            }

            return result;
        }
        catch
        {
            _staging?.Drop();

            throw;
        }
    }

    public ValueTask<TResult> ExecuteAsync(
        QueryCommand command,
        CancellationToken cancellationToken
    )
    {
        OpenOrAbandon(command);

        return ExecuteOrDropAsync(_rows, command, _staging, _fetches, cancellationToken);
    }

    public void Complete(TResult result)
    {
        _staging?.Publish();

        foreach (var fetch in _fetches)
        {
            fetch.Fill();
        }
    }

    /// <summary>Opens the parents' set; a failed open disposes the command it will never execute.</summary>
    private void OpenOrAbandon(QueryCommand command)
    {
        try
        {
            _staging?.Open(_parents);
        }
        catch
        {
            command.Abandon();

            throw;
        }
    }

    private static async ValueTask<TResult> ExecuteOrDropAsync(
        MaterializedRows<TResult, TMaterializer> rows,
        QueryCommand command,
        CallStaging? staging,
        CollectionFetch[] fetches,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var result = await rows.ExecuteAsync(command, cancellationToken).ConfigureAwait(false);
            var parents = ParentsOf(result);

            foreach (var fetch in fetches)
            {
                await fetch.ExecuteAsync(parents, staging, cancellationToken).ConfigureAwait(false);
            }

            return result;
        }
        catch
        {
            staging?.Drop();

            throw;
        }
    }

    /// <summary>The returned parents in result order: the list, the one entity, or none.</summary>
    private static IReadOnlyList<object> ParentsOf(TResult result) =>
        result switch
        {
            IReadOnlyList<TEntity> list => list,
            TEntity one => [one],
            _ => [],
        };
}
