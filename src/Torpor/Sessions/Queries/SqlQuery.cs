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
    private readonly IEntityRowsSource _entities;
    private readonly IRowReaderSource _rowReaders;
    private readonly ValueConversions _conversions;
    private readonly MappedNames _names;
    private readonly ParameterSink _parameters;

    private OwnedCommand _command;
    private bool? _readOnly;

    /// <summary>Starts a query over a new command of <paramref name="origin"/>.</summary>
    /// <param name="origin">The session that prepared the query.</param>
    /// <param name="entities">Where <see cref="AddEntity{TEntity}()"/> finds how rows become entities.</param>
    /// <param name="rowReaders">Where <see cref="SetResultTransformer{TResult}"/> finds the row reader of its execution.</param>
    /// <param name="command">The command, created and not executed; the query owns it.</param>
    /// <param name="binder">The binder of the session's driver.</param>
    /// <param name="conversions">The value conversions of the session's factory.</param>
    /// <param name="names">The quoted names of the factory's entities, which <see cref="MappedName"/> holes are written from.</param>
    public SqlQuery(
        IQueryOrigin origin,
        IEntityRowsSource entities,
        IRowReaderSource rowReaders,
        DbCommand command,
        IParameterBinder binder,
        ValueConversions conversions,
        MappedNames names
    )
    {
        _origin = origin;
        _entities = entities;
        _rowReaders = rowReaders;
        _conversions = conversions;
        _names = names;
        _parameters = new ParameterSink(command.Parameters, binder);
        _command = new OwnedCommand(command);
        Placeholders = binder.Placeholders;
    }

    /// <summary>Gets the placeholder style of the session's driver.</summary>
    public PlaceholderStyle Placeholders { get; }

    /// <summary>Gets the quoted names of the factory's entities.</summary>
    internal MappedNames Names => _names;

    /// <summary>Tells whether <paramref name="session"/> prepared this query.</summary>
    public bool IsPreparedBy(ISession session) => ReferenceEquals(_origin, session);

    /// <summary>Binds the next parameter through the factory's value conversions.</summary>
    public void Bind<T>(T value) => _conversions.Bind(_parameters, value);

    /// <summary>Binds the next parameter, a nullable value, through the factory's value conversions.</summary>
    public void BindNullable<T>(T? value)
        where T : struct => _conversions.BindNullable(_parameters, value);

    /// <summary>Sets the text of the command, once every hole is bound.</summary>
    public void Ready(string commandText) => _command.Current.CommandText = commandText;

    /// <summary>Disposes the command of a query that will never run.</summary>
    public void Abandon() => _command.Abandon();

    public ISQLQuery SetReadOnly(bool readOnly)
    {
        _command.EnsureRunnable(_origin);
        _readOnly = readOnly;

        return this;
    }

    public ISQLQuery<TEntity> AddEntity<TEntity>()
        where TEntity : class => AddEntity<TEntity>(EntityRefresh.None);

    public ISQLQuery<TEntity> AddEntity<TEntity>(EntityRefresh refresh)
        where TEntity : class
    {
        if (!Enum.IsDefined(refresh))
        {
            throw new ArgumentOutOfRangeException(
                nameof(refresh),
                refresh,
                "Not an EntityRefresh."
            );
        }

        _command.EnsureRunnable(_origin);

        var rows = EntityRowsOrAbandon<TEntity>(refresh);

        return new SqlEntityQuery<TEntity>(_origin, Take(), rows, _readOnly);
    }

    public ISQLQuery<TResult> SetResultTransformer<TResult>(ResultTransformer<TResult> transformer)
        where TResult : class
    {
        ArgumentNullException.ThrowIfNull(transformer);

        _command.EnsureRunnable(_origin);

        var rows = RowReaderOrAbandon(transformer);

        return new SqlProjectionQuery<TResult>(_origin, Take(), rows);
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
    /// its session usable, and no other statement of the session executing. A failed check spends
    /// the query and disposes the command.
    /// </summary>
    private void EnsureRunnable() => _command.EnsureExecutable(_origin);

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
    private EntityRows<TEntity> EntityRowsOrAbandon<TEntity>(EntityRefresh refresh)
        where TEntity : class
    {
        try
        {
            return _entities
                .EntityRowsOf<TEntity>(_command.Current.CommandText)
                .Refreshing(refresh);
        }
        catch
        {
            Abandon();

            throw;
        }
    }

    /// <summary>
    /// Creates the row reader of this command through <paramref name="transformer"/>; a projection
    /// that cannot give its shape (a hand-written one whose static initializer throws) spends the
    /// query and disposes the command.
    /// </summary>
    private RowReader<TResult> RowReaderOrAbandon<TResult>(ResultTransformer<TResult> transformer)
        where TResult : class
    {
        try
        {
            return _rowReaders.RowReaderOf(transformer, _command.Current.CommandText);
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

    private DbCommand Take() => _command.Take();
}
