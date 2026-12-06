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
/// once: when a hole fails to bind, or another session's <c>CreateSQLQuery</c> rejects it
/// (<see cref="Abandon"/>); when a usage check of a result method fails (the usability check, the
/// result type check), which also calls <see cref="Abandon"/>; or, once the command is taken, on a
/// failure of the flush or through <see cref="QueryCommand"/>, which disposes it when the execution
/// ends. The usage checks and the token check run without taking the command, so a call cancelled
/// up front leaves the query usable; the command is taken only after them, so a second result
/// method finds none and throws without touching it. Disposing once matters: Npgsql keeps a
/// disposed command to hand it out again from its connection, so a second dispose could reset a
/// command another query is using. A query that never runs is left to the garbage collector; its
/// command was never executed, so it holds no connection and no server resource.
/// </para>
/// <para>
/// <b>Running.</b> A result method checks that the query is not spent, that the session is usable
/// and that the result type can be read, throwing from the call; then the asynchronous ones check
/// the token; then it takes the command and hands it to <see cref="QueryRun"/>, which runs the statement
/// between the hooks of the flush policy's <see cref="QueryExecution"/>. A token cancelled at the
/// call returns a cancelled task and leaves the query usable.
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

    public ISQLQuery<TEntity> AddEntity<TEntity>()
        where TEntity : class
    {
        EnsureRunnable();

        var rows = EntityRowsOrAbandon<TEntity>();

        return new SqlEntityQuery<TEntity>(_origin, Take(), rows);
    }

    public T? UniqueResult<T>() =>
        QueryRun.Run<T?, MaterializedRows<T?, UniqueScalar<T>>>(
            _origin,
            StartScalar<T>(),
            UniqueRows<T>(),
            StatementKind.Query
        );

    public ValueTask<T?> UniqueResultAsync<T>(CancellationToken cancellationToken = default)
    {
        EnsureRunnableScalar<T>();

        return cancellationToken.IsCancellationRequested
            ? ValueTask.FromCanceled<T?>(cancellationToken)
            : QueryRun.RunAsync<T?, MaterializedRows<T?, UniqueScalar<T>>>(
                _origin,
                Take(),
                UniqueRows<T>(),
                StatementKind.Query,
                cancellationToken
            );
    }

    public IList<T?> List<T>() =>
        QueryRun.Run<IList<T?>, MaterializedRows<IList<T?>, ScalarList<T>>>(
            _origin,
            StartScalar<T>(),
            ListRows<T>(),
            StatementKind.Query
        );

    public ValueTask<IList<T?>> ListAsync<T>(CancellationToken cancellationToken = default)
    {
        EnsureRunnableScalar<T>();

        return cancellationToken.IsCancellationRequested
            ? ValueTask.FromCanceled<IList<T?>>(cancellationToken)
            : QueryRun.RunAsync<IList<T?>, MaterializedRows<IList<T?>, ScalarList<T>>>(
                _origin,
                Take(),
                ListRows<T>(),
                StatementKind.Query,
                cancellationToken
            );
    }

    public int ExecuteUpdate() =>
        QueryRun.Run<int, AffectedRows>(_origin, Start(), default, StatementKind.Command);

    public ValueTask<int> ExecuteUpdateAsync(CancellationToken cancellationToken = default)
    {
        EnsureRunnable();

        return cancellationToken.IsCancellationRequested
            ? ValueTask.FromCanceled<int>(cancellationToken)
            : QueryRun.RunAsync<int, AffectedRows>(
                _origin,
                Take(),
                default,
                StatementKind.Command,
                cancellationToken
            );
    }

    private MaterializedRows<T?, UniqueScalar<T>> UniqueRows<T>() =>
        new(new UniqueScalar<T>(_conversions), CommandBehavior.Default);

    private MaterializedRows<IList<T?>, ScalarList<T>> ListRows<T>() =>
        new(new ScalarList<T>(_conversions), CommandBehavior.Default);

    /// <summary>
    /// Checks, before any I/O and without taking the command, that the query can run: not spent,
    /// and its session usable. A failed usability check spends the query and disposes the command.
    /// </summary>
    private void EnsureRunnable()
    {
        if (_command is null)
        {
            throw AlreadyUsed();
        }

        try
        {
            _origin.ThrowIfUnusable();
        }
        catch
        {
            Abandon();

            throw;
        }
    }

    /// <summary>
    /// <see cref="EnsureRunnable"/>, then checks that <typeparamref name="T"/> can be a
    /// single-column result: not a mapped entity, a component, an ambiguous type or an unsupported
    /// nullable. A rejected type spends the query and disposes the command.
    /// </summary>
    private void EnsureRunnableScalar<T>()
    {
        EnsureRunnable();

        try
        {
            _conversions.EnsureScalar<T>();
        }
        catch
        {
            Abandon();

            throw;
        }
    }

    /// <summary>
    /// Finds how the rows become entities of <typeparamref name="TEntity"/>, with the command's
    /// text as the key of its column map; an unmapped type spends the query and disposes the
    /// command.
    /// </summary>
    private EntityRows<TEntity> EntityRowsOrAbandon<TEntity>()
        where TEntity : class
    {
        try
        {
            return _origin.EntityRowsOf<TEntity>(_command!.CommandText);
        }
        catch
        {
            Abandon();

            throw;
        }
    }

    /// <summary>Checks the query and takes its command for a synchronous execution.</summary>
    private DbCommand Start()
    {
        EnsureRunnable();

        return Take();
    }

    /// <summary>Checks the query and the result type, and takes the command.</summary>
    private DbCommand StartScalar<T>()
    {
        EnsureRunnableScalar<T>();

        return Take();
    }

    /// <summary>
    /// Takes the command, which the caller checked is still there; a concurrent misuse that took it
    /// in between gets the same error as a second execution.
    /// </summary>
    private DbCommand Take() => TakeCommand() ?? throw AlreadyUsed();

    private DbCommand? TakeCommand()
    {
        var command = _command;

        _command = null;

        return command;
    }

    /// <summary>The error of a query already executed, or consumed by <see cref="AddEntity{TEntity}"/>.</summary>
    /// <returns>The exception.</returns>
    internal static InvalidOperationException AlreadyUsed() =>
        new(
            "This query was already used: a query executes once, and AddEntity hands it over to the query it returns. Build a new one with CreateSQLQuery."
        );
}
