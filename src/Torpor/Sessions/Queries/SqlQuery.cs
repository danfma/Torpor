using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Conversion;
using Torpor.Sessions.Flushing;
using Torpor.Sql;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Queries;

/// <summary>
/// A native query: built by <see cref="SqlQueryHandler"/> over a command its origin session created,
/// then run once by a result method (ADR-0006, Decisions 3, 9 and 12).
/// </summary>
/// <remarks>
/// <para>
/// <b>Who disposes the command.</b> The query owns it from its preparation and disposes it exactly
/// once: when a hole fails to bind (<see cref="Abandon"/>), when another session's
/// <c>CreateSQLQuery</c> rejects it, on any failure before the execution (the usability check, the
/// result type check, a cancelled token, the flush), or through <see cref="QueryCommand"/>, which
/// disposes it when the execution ends. A result method takes the command before anything can fail,
/// so a second one finds none and throws without touching it. Disposing once matters: Npgsql keeps
/// a disposed command to hand it out again from its connection, so a second dispose could reset a
/// command another query is using. A query that never runs is left to the garbage collector; its
/// command was never executed, so it holds no connection and no server resource.
/// </para>
/// <para>
/// <b>Running.</b> A result method takes the command, checks the session and the result type, then
/// runs its statement between the hooks of the <see cref="QueryExecution"/> the session's flush
/// policy picks: <see cref="QueryExecution.BeforeStatement"/>, the statement through
/// <see cref="QueryCommand"/> (whose boundary makes the user's transaction rollback-only when a
/// driver call fails), then <see cref="QueryExecution.AfterStatement"/> or, on failure,
/// <see cref="QueryExecution.StatementFailed"/>, only when the first hook began a transaction. The
/// run sequence is generic over the statement and non-virtual; only the hooks are virtual.
/// </para>
/// </remarks>
internal sealed class SqlQuery : ISQLQuery
{
    private readonly IQueryOrigin _origin;
    private readonly ValueConversions _conversions;
    private readonly ParameterSink _parameters;

    private DbCommand? _command;

    /// <summary>Starts a query over a new command of <paramref name="origin"/>.</summary>
    /// <param name="origin">The session that prepared the query.</param>
    /// <param name="command">The command, created and not executed; the query owns it.</param>
    /// <param name="binder">The binder of the session's driver.</param>
    /// <param name="conversions">The value conversions of the session's factory.</param>
    public SqlQuery(
        IQueryOrigin origin,
        DbCommand command,
        IParameterBinder binder,
        ValueConversions conversions
    )
    {
        _origin = origin;
        _conversions = conversions;
        _parameters = new ParameterSink(command.Parameters, binder);
        _command = command;
        Placeholders = binder.Placeholders;
    }

    /// <summary>Gets the placeholder style of the session's driver.</summary>
    public PlaceholderStyle Placeholders { get; }

    /// <summary>Tells whether <paramref name="session"/> prepared this query.</summary>
    public bool IsPreparedBy(ISession session) => ReferenceEquals(_origin, session);

    /// <summary>Binds the next parameter through the factory's value conversions.</summary>
    public void Bind<T>(T value) => _conversions.Bind(_parameters, value);

    /// <summary>Binds the next parameter, a nullable value, through the factory's value conversions.</summary>
    public void BindNullable<T>(T? value)
        where T : struct => _conversions.BindNullable(_parameters, value);

    /// <summary>Sets the text of the command, once every hole is bound.</summary>
    public void Ready(string commandText) => _command!.CommandText = commandText;

    /// <summary>Disposes the command of a query that will never run.</summary>
    public void Abandon() => TakeCommand()?.Dispose();

    public T? UniqueResult<T>() =>
        Run<T?, MaterializedRows<T?, UniqueScalar<T>>>(
            StartScalar<T>(),
            UniqueRows<T>(),
            StatementKind.Query
        );

    public ValueTask<T?> UniqueResultAsync<T>(CancellationToken cancellationToken = default) =>
        RunAsync<T?, MaterializedRows<T?, UniqueScalar<T>>>(
            StartScalar<T>(),
            UniqueRows<T>(),
            StatementKind.Query,
            cancellationToken
        );

    public IList<T?> List<T>() =>
        Run<IList<T?>, MaterializedRows<IList<T?>, ScalarList<T>>>(
            StartScalar<T>(),
            ListRows<T>(),
            StatementKind.Query
        );

    public ValueTask<IList<T?>> ListAsync<T>(CancellationToken cancellationToken = default) =>
        RunAsync<IList<T?>, MaterializedRows<IList<T?>, ScalarList<T>>>(
            StartScalar<T>(),
            ListRows<T>(),
            StatementKind.Query,
            cancellationToken
        );

    public int ExecuteUpdate() => Run<int, AffectedRows>(Start(), default, StatementKind.Command);

    public ValueTask<int> ExecuteUpdateAsync(CancellationToken cancellationToken = default) =>
        RunAsync<int, AffectedRows>(Start(), default, StatementKind.Command, cancellationToken);

    private MaterializedRows<T?, UniqueScalar<T>> UniqueRows<T>() =>
        new(new UniqueScalar<T>(_conversions), CommandBehavior.Default);

    private MaterializedRows<IList<T?>, ScalarList<T>> ListRows<T>() =>
        new(new ScalarList<T>(_conversions), CommandBehavior.Default);

    /// <summary>
    /// Takes the command for an execution and checks that the session can run it, before any I/O.
    /// A failure disposes the command; either way the query is spent.
    /// </summary>
    private DbCommand Start()
    {
        var command = TakeCommand()
            ?? throw new InvalidOperationException(
                "This query was already used: a query executes once. Build a new one with CreateSQLQuery."
            );

        try
        {
            _origin.ThrowIfUnusable();
        }
        catch
        {
            command.Dispose();

            throw;
        }

        return command;
    }

    /// <summary>
    /// <see cref="Start"/>, then checks that <typeparamref name="T"/> can be a single-column result:
    /// not a mapped entity, a component, an ambiguous type or an unsupported nullable.
    /// </summary>
    private DbCommand StartScalar<T>()
    {
        var command = Start();

        try
        {
            _conversions.EnsureScalar<T>();
        }
        catch
        {
            command.Dispose();

            throw;
        }

        return command;
    }

    private DbCommand? TakeCommand()
    {
        var command = _command;

        _command = null;

        return command;
    }

    private TResult Run<TResult, TStatement>(
        DbCommand command,
        TStatement statement,
        StatementKind kind
    )
        where TStatement : struct, IQueryStatement<TResult>
    {
        var flushing = _origin.Flushing;
        var execution = _origin.ExecutionFor(kind);
        var scoped = BeforeStatement(execution, flushing, command);
        var query = new QueryCommand(_origin.Connection, command, _origin.Transactions);

        if (!scoped)
        {
            return statement.Execute(query);
        }

        try
        {
            var result = statement.Execute(query);

            execution.AfterStatement(flushing);

            return result;
        }
        catch
        {
            execution.StatementFailed(flushing);

            throw;
        }
    }

    /// <summary>
    /// The asynchronous run. When the flush completes synchronously and began no transaction (a
    /// clean session, or a mode that does not flush), it returns the statement's own task, so the
    /// call adds no state machine of its own.
    /// </summary>
    private ValueTask<TResult> RunAsync<TResult, TStatement>(
        DbCommand command,
        TStatement statement,
        StatementKind kind,
        CancellationToken cancellationToken
    )
        where TStatement : struct, IQueryStatement<TResult>
    {
        if (cancellationToken.IsCancellationRequested)
        {
            command.Dispose();

            return ValueTask.FromCanceled<TResult>(cancellationToken);
        }

        var execution = _origin.ExecutionFor(kind);
        var before = BeforeStatementAsync(execution, _origin.Flushing, cancellationToken);

        if (!before.IsCompletedSuccessfully)
        {
            return RunAfterFlushAsync<TResult, TStatement>(
                execution,
                before,
                command,
                statement,
                cancellationToken
            );
        }

        var query = new QueryCommand(_origin.Connection, command, _origin.Transactions);

        return before.Result
            ? RunScopedAsync<TResult, TStatement>(execution, query, statement, cancellationToken)
            : statement.ExecuteAsync(query, cancellationToken);
    }

    /// <summary>Awaits a flush that did not complete synchronously, then runs the statement.</summary>
    private async ValueTask<TResult> RunAfterFlushAsync<TResult, TStatement>(
        QueryExecution execution,
        ValueTask<bool> before,
        DbCommand command,
        TStatement statement,
        CancellationToken cancellationToken
    )
        where TStatement : struct, IQueryStatement<TResult>
    {
        var scoped = false;

        try
        {
            scoped = await before.ConfigureAwait(false);
        }
        catch
        {
            await command.DisposeAsync().ConfigureAwait(false);

            throw;
        }

        var query = new QueryCommand(_origin.Connection, command, _origin.Transactions);

        return scoped
            ? await RunScopedAsync<TResult, TStatement>(
                    execution,
                    query,
                    statement,
                    cancellationToken
                )
                .ConfigureAwait(false)
            : await statement.ExecuteAsync(query, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Runs the statement inside the transaction the flush began, then ends it.</summary>
    private async ValueTask<TResult> RunScopedAsync<TResult, TStatement>(
        QueryExecution execution,
        QueryCommand query,
        TStatement statement,
        CancellationToken cancellationToken
    )
        where TStatement : struct, IQueryStatement<TResult>
    {
        var flushing = _origin.Flushing;

        try
        {
            var result = await statement
                .ExecuteAsync(query, cancellationToken)
                .ConfigureAwait(false);

            await execution.AfterStatementAsync(flushing, cancellationToken).ConfigureAwait(false);

            return result;
        }
        catch
        {
            await execution.StatementFailedAsync(flushing).ConfigureAwait(false);

            throw;
        }
    }

    private static bool BeforeStatement(
        QueryExecution execution,
        IFlushTarget flushing,
        DbCommand command
    )
    {
        try
        {
            return execution.BeforeStatement(flushing);
        }
        catch
        {
            command.Dispose();

            throw;
        }
    }

    /// <summary>
    /// Starts the hook, turning a synchronous throw into a faulted task, so the caller disposes the
    /// command in one place.
    /// </summary>
    private static ValueTask<bool> BeforeStatementAsync(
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
}
