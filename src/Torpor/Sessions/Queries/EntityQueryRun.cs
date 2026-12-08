using System.Data;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Flushing;

namespace Torpor.Sessions.Queries;

/// <summary>
/// How a query that returns tracked entities runs (ADR-0006, Decision 9), in one place for every
/// caller: outside the user's transaction (a <c>SessionTransaction</c>, or the application's
/// supplied one) the rows run as <see cref="StagedRows{TResult, TMaterializer}"/>, which stages
/// the new entities and publishes them once the call succeeded; inside one they run as plain
/// <see cref="MaterializedRows{TResult, TMaterializer}"/> and join the identity map as they are
/// read.
/// </summary>
internal static class EntityQueryRun
{
    /// <summary>
    /// Tells whether a call made now stages its new entities: only outside the user's transaction,
    /// read through the same predicate the flush policy reads.
    /// </summary>
    /// <param name="origin">The session that runs the call.</param>
    /// <returns><see langword="true"/> outside the user's transaction.</returns>
    public static bool Stages(IQueryOrigin origin) => !origin.InUserTransaction;

    /// <summary>Runs the command and turns its rows into entities; the command is disposed whatever happens.</summary>
    /// <typeparam name="TResult">The result.</typeparam>
    /// <typeparam name="TMaterializer">How the rows become the result.</typeparam>
    /// <param name="origin">The session that prepared the command.</param>
    /// <param name="command">The command, prepared and not executed.</param>
    /// <param name="materializer">The materializer, built for <paramref name="staged"/>.</param>
    /// <param name="staged">Whether the call stages its new entities, as <see cref="Stages"/> told.</param>
    /// <returns>The result.</returns>
    public static TResult Run<TResult, TMaterializer>(
        IQueryOrigin origin,
        DbCommand command,
        TMaterializer materializer,
        bool staged
    )
        where TMaterializer : struct, IEntityMaterializer<TResult> =>
        staged
            ? QueryRun.Run<TResult, StagedRows<TResult, TMaterializer>>(
                origin,
                command,
                new StagedRows<TResult, TMaterializer>(materializer, CommandBehavior.Default),
                StatementKind.Query
            )
            : QueryRun.Run<TResult, MaterializedRows<TResult, TMaterializer>>(
                origin,
                command,
                new MaterializedRows<TResult, TMaterializer>(materializer, CommandBehavior.Default),
                StatementKind.Query
            );

    /// <summary>Runs the command asynchronously; see <see cref="Run{TResult, TMaterializer}"/>.</summary>
    /// <typeparam name="TResult">The result.</typeparam>
    /// <typeparam name="TMaterializer">How the rows become the result.</typeparam>
    /// <param name="origin">The session that prepared the command.</param>
    /// <param name="command">The command, prepared and not executed.</param>
    /// <param name="materializer">The materializer, built for <paramref name="staged"/>.</param>
    /// <param name="staged">Whether the call stages its new entities.</param>
    /// <param name="cancellationToken">Cancels the statement; the caller checked it before taking the command.</param>
    /// <returns>The result.</returns>
    public static ValueTask<TResult> RunAsync<TResult, TMaterializer>(
        IQueryOrigin origin,
        DbCommand command,
        TMaterializer materializer,
        bool staged,
        CancellationToken cancellationToken
    )
        where TMaterializer : struct, IEntityMaterializer<TResult> =>
        staged
            ? QueryRun.RunAsync<TResult, StagedRows<TResult, TMaterializer>>(
                origin,
                command,
                new StagedRows<TResult, TMaterializer>(materializer, CommandBehavior.Default),
                StatementKind.Query,
                cancellationToken
            )
            : QueryRun.RunAsync<TResult, MaterializedRows<TResult, TMaterializer>>(
                origin,
                command,
                new MaterializedRows<TResult, TMaterializer>(materializer, CommandBehavior.Default),
                StatementKind.Query,
                cancellationToken
            );
}
