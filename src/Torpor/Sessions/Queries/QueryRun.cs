using System;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Flushing;

namespace Torpor.Sessions.Queries;

/// <summary>
/// The execution sequence of one native statement (ADR-0006, Decisions 9 and 12), shared by every
/// query type: <see cref="QueryExecution.BeforeStatement"/>, the statement through
/// <see cref="QueryCommand"/>, then, when the first hook began a transaction,
/// <see cref="QueryExecution.AfterStatement"/>, or <see cref="QueryExecution.StatementFailed"/> on
/// failure; last, once the whole call succeeded, the statement's own
/// <see cref="IQueryStatement{TResult}.Complete"/>.
/// </summary>
/// <remarks>
/// <para>
/// It owns the command it receives: every failure before the statement runs disposes it, and the
/// statement's <see cref="QueryCommand"/> disposes it after. The sequence is generic over a struct
/// statement and never virtual; only the flush hooks are, and they are not generic, so Native AOT
/// needs no runtime lookup.
/// </para>
/// <para>
/// <b>The clean asynchronous path.</b> When the flush hook completes synchronously and began no
/// transaction (a clean session, or a mode that does not flush) and the statement completes nothing,
/// <see cref="RunAsync"/> returns the statement's own task: it is not an <see langword="async"/>
/// method, so the call adds no state machine.
/// </para>
/// </remarks>
internal static class QueryRun
{
    /// <summary>Runs a statement of <paramref name="origin"/> on <paramref name="command"/>.</summary>
    /// <typeparam name="TResult">The statement's result.</typeparam>
    /// <typeparam name="TStatement">The statement.</typeparam>
    /// <param name="origin">The session that prepared the command.</param>
    /// <param name="command">The command, prepared and not executed; disposed whatever happens.</param>
    /// <param name="statement">The statement.</param>
    /// <param name="kind">How the statement returns its result, which decides its flush.</param>
    /// <returns>The result.</returns>
    public static TResult Run<TResult, TStatement>(
        IQueryOrigin origin,
        DbCommand command,
        TStatement statement,
        StatementKind kind
    )
        where TStatement : struct, IQueryStatement<TResult>
    {
        var execution = ExecutionOrDispose(origin, command, kind);

        if (ReferenceEquals(execution, ExecuteOnly.Instance))
        {
            var direct = new QueryCommand(origin.Connection, command, origin.Transactions);

            return Completed(ref statement, statement.Execute(direct));
        }

        var flushing = FlushingOrDispose(origin, command, execution);
        var (scoped, query) = BeginFlushed(flushing, execution, command);
        var result = scoped
            ? ExecuteScoped<TResult, TStatement>(flushing, execution, query, ref statement)
            : statement.Execute(query);

        return Completed(ref statement, result);
    }

    /// <summary>Runs a statement asynchronously; see <see cref="Run"/>.</summary>
    /// <typeparam name="TResult">The statement's result.</typeparam>
    /// <typeparam name="TStatement">The statement.</typeparam>
    /// <param name="origin">The session that prepared the command.</param>
    /// <param name="command">The command, prepared and not executed; disposed whatever happens.</param>
    /// <param name="statement">The statement.</param>
    /// <param name="kind">How the statement returns its result, which decides its flush.</param>
    /// <param name="cancellationToken">
    /// Cancels the flush and the statement; the caller checked it before taking the command.
    /// </param>
    /// <returns>The result.</returns>
    public static ValueTask<TResult> RunAsync<TResult, TStatement>(
        IQueryOrigin origin,
        DbCommand command,
        TStatement statement,
        StatementKind kind,
        CancellationToken cancellationToken
    )
        where TStatement : struct, IQueryStatement<TResult>
    {
        var execution = ExecutionOrDispose(origin, command, kind);

        if (ReferenceEquals(execution, ExecuteOnly.Instance))
        {
            var direct = new QueryCommand(origin.Connection, command, origin.Transactions);

            return statement.CompletesOnSuccess
                ? RunDirectToCompletionAsync<TResult, TStatement>(
                    direct,
                    statement,
                    cancellationToken
                )
                : statement.ExecuteAsync(direct, cancellationToken);
        }

        var flushing = FlushingOrDispose(origin, command, execution);
        var before = StartBeforeStatementAsync(execution, flushing.Flushing, cancellationToken);
        var query = new QueryCommand(origin.Connection, command, origin.Transactions);

        if (!before.IsCompletedSuccessfully)
        {
            return RunAfterFlushAsync<TResult, TStatement>(
                flushing,
                execution,
                before,
                command,
                query,
                statement,
                cancellationToken
            );
        }

        var scoped = before.Result;

        if (scoped || statement.CompletesOnSuccess)
        {
            return RunToCompletionAsync<TResult, TStatement>(
                flushing,
                execution,
                scoped,
                query,
                statement,
                cancellationToken
            );
        }

        return statement.ExecuteAsync(query, cancellationToken);
    }

    private static async ValueTask<TResult> RunDirectToCompletionAsync<TResult, TStatement>(
        QueryCommand query,
        TStatement statement,
        CancellationToken cancellationToken
    )
        where TStatement : struct, IQueryStatement<TResult>
    {
        var result = await statement.ExecuteAsync(query, cancellationToken).ConfigureAwait(false);

        return Completed(ref statement, result);
    }

    /// <summary>
    /// Runs the first flush hook, disposing the command when it fails so the command is owned from
    /// the start.
    /// </summary>
    private static (bool Scoped, QueryCommand Query) BeginFlushed(
        IFlushingQueryOrigin origin,
        QueryExecution execution,
        DbCommand command
    )
    {
        try
        {
            var scoped = execution.BeforeStatement(origin.Flushing);

            return (scoped, new QueryCommand(origin.Connection, command, origin.Transactions));
        }
        catch
        {
            command.Dispose();

            throw;
        }
    }

    /// <summary>
    /// Refuses a statement while another one of the session is executing (a converter calling back
    /// into the session, ADR-0006, Decision 11), before any flush hook can touch the running call's
    /// transaction, then asks <paramref name="origin"/> how this statement executes, disposing the
    /// command if either fails.
    /// </summary>
    private static QueryExecution ExecutionOrDispose(
        IQueryOrigin origin,
        DbCommand command,
        StatementKind kind
    )
    {
        try
        {
            origin.Connection.Guard.ThrowIfReading();

            return origin.ExecutionFor(kind);
        }
        catch
        {
            command.Dispose();

            throw;
        }
    }

    private static IFlushingQueryOrigin FlushingOrDispose(
        IQueryOrigin origin,
        DbCommand command,
        QueryExecution execution
    )
    {
        if (origin is IFlushingQueryOrigin flushing)
        {
            return flushing;
        }

        command.Dispose();

        throw new InvalidOperationException(
            $"Query origin '{origin.GetType().Name}' returned '{execution.GetType().Name}' without implementing '{nameof(IFlushingQueryOrigin)}'."
        );
    }

    /// <summary>
    /// Starts the first hook, turning a synchronous throw into a faulted task, so the caller
    /// disposes the command in one place (<see cref="ScopedOrDisposeAsync"/>).
    /// </summary>
    private static ValueTask<bool> StartBeforeStatementAsync(
        QueryExecution execution,
        IFlushTarget flushing,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return execution.BeforeStatementAsync(flushing, cancellationToken);
        }
        catch (Exception exception)
        {
            return ValueTask.FromException<bool>(exception);
        }
    }

    private static TResult ExecuteScoped<TResult, TStatement>(
        IFlushingQueryOrigin origin,
        QueryExecution execution,
        QueryCommand query,
        ref TStatement statement
    )
        where TStatement : struct, IQueryStatement<TResult>
    {
        var result = ExecuteOrRollBack<TResult, TStatement>(
            origin,
            execution,
            query,
            ref statement
        );

        // Outside the rollback: a commit that fails has an unknown outcome and discards the session
        // itself, so nothing is rolled back or returned to pending after it.
        execution.AfterStatement(origin.Flushing);

        return result;
    }

    /// <summary>Executes the statement; when it fails, rolls the flush's transaction back first.</summary>
    private static TResult ExecuteOrRollBack<TResult, TStatement>(
        IFlushingQueryOrigin origin,
        QueryExecution execution,
        QueryCommand query,
        ref TStatement statement
    )
        where TStatement : struct, IQueryStatement<TResult>
    {
        try
        {
            return statement.Execute(query);
        }
        catch
        {
            execution.StatementFailed(origin.Flushing);

            throw;
        }
    }

    /// <summary>Awaits a flush that did not complete synchronously, then runs the statement.</summary>
    private static async ValueTask<TResult> RunAfterFlushAsync<TResult, TStatement>(
        IFlushingQueryOrigin origin,
        QueryExecution execution,
        ValueTask<bool> before,
        DbCommand command,
        QueryCommand query,
        TStatement statement,
        CancellationToken cancellationToken
    )
        where TStatement : struct, IQueryStatement<TResult>
    {
        var scoped = await ScopedOrDisposeAsync(before, command).ConfigureAwait(false);

        return await RunToCompletionAsync<TResult, TStatement>(
                origin,
                execution,
                scoped,
                query,
                statement,
                cancellationToken
            )
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Awaits the first hook; when it failed, the statement never runs, so the command is disposed
    /// here.
    /// </summary>
    /// <returns>Whether the hook began a transaction around the statement.</returns>
    private static async ValueTask<bool> ScopedOrDisposeAsync(
        ValueTask<bool> before,
        DbCommand command
    )
    {
        try
        {
            return await before.ConfigureAwait(false);
        }
        catch
        {
            await command.DisposeAsync().ConfigureAwait(false);

            throw;
        }
    }

    /// <summary>
    /// Runs the statement, inside the transaction the flush began when <paramref name="scoped"/>,
    /// then completes it. The statement is this method's own local throughout, so the state
    /// <see cref="IQueryStatement{TResult}.Execute"/> leaves in it reaches
    /// <see cref="IQueryStatement{TResult}.Complete"/> on both paths. <c>Complete</c> runs after the
    /// commit, outside the rollback; so is the commit itself: a failed commit has an unknown outcome
    /// and discards the session, and nothing is rolled back or returned to pending after it.
    /// </summary>
    private static async ValueTask<TResult> RunToCompletionAsync<TResult, TStatement>(
        IFlushingQueryOrigin origin,
        QueryExecution execution,
        bool scoped,
        QueryCommand query,
        TStatement statement,
        CancellationToken cancellationToken
    )
        where TStatement : struct, IQueryStatement<TResult>
    {
        if (!scoped)
        {
            var unscoped = await statement
                .ExecuteAsync(query, cancellationToken)
                .ConfigureAwait(false);

            return Completed(ref statement, unscoped);
        }

        var executed = false;

        try
        {
            var result = await statement
                .ExecuteAsync(query, cancellationToken)
                .ConfigureAwait(false);

            executed = true;

            await execution
                .AfterStatementAsync(origin.Flushing, cancellationToken)
                .ConfigureAwait(false);

            return Completed(ref statement, result);
        }
        catch when (!executed)
        {
            await execution.StatementFailedAsync(origin.Flushing).ConfigureAwait(false);

            throw;
        }
    }

    /// <summary>Runs the statement's completion step, when it has one, on the caller's instance.</summary>
    private static TResult Completed<TResult, TStatement>(ref TStatement statement, TResult result)
        where TStatement : struct, IQueryStatement<TResult>
    {
        if (statement.CompletesOnSuccess)
        {
            statement.Complete(result);
        }

        return result;
    }
}
