using System;
using System.Data;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;

namespace Torpor.Sessions.Connections;

/// <summary>
/// The connection of one session and the driver transaction its commands and batches join while
/// one is active. It has a sync and an async flavour of every member that may perform I/O.
/// </summary>
/// <remarks>
/// <para>
/// Creating the connection is split from opening it (ADR-0006, Decision 3). Each execution
/// enlists its statement in the transaction active at that moment, not at creation. A connection
/// that opened and is no longer open is never reopened: the session keeps one connection from its
/// first use to its dispose, so the operation throws instead. After dispose, every member that
/// needs the connection throws <see cref="ObjectDisposedException"/>.
/// </para>
/// <para>
/// The strategy decides who owns what (ADR-0018). <see cref="OwnedConnection"/> creates the
/// connection on first use (no I/O), opens it on the first execution, and disposes the connection,
/// and any transaction still attached, with the session; a first open that failed or was cancelled
/// leaves it created and not opened, and the next execution opens the same object again.
/// <see cref="SuppliedConnection"/> starts opened and inside the application's transaction, and
/// disposing it only drops the references. Where the session began a transaction, the caller that
/// began it owns it: it ends it, detaches it and disposes it.
/// </para>
/// </remarks>
internal abstract class SessionConnection : IDisposable, IAsyncDisposable
{
    private DbConnection? _connection;
    private DbTransaction? _transaction;
    private bool _opened;
    private bool _disposed;
    private OpenReaderGuard _guard;

    /// <summary>Creates the connection state a strategy starts from.</summary>
    /// <param name="connection">The connection, or <see langword="null"/> to create it on first use.</param>
    /// <param name="transaction">The transaction the commands join from the start, if any.</param>
    /// <param name="opened">Whether the connection counts as opened by the session already.</param>
    protected SessionConnection(DbConnection? connection, DbTransaction? transaction, bool opened)
    {
        _connection = connection;
        _transaction = transaction;
        _opened = opened;
    }

    /// <summary>
    /// Gets the guard of the statement executing on this connection (ADR-0006, Decision 11), by
    /// reference: the connection owns it, and the session, its transactions and its queries check
    /// it.
    /// </summary>
    public ref OpenReaderGuard Guard => ref _guard;

    /// <summary>Gets a value indicating whether commands join a transaction.</summary>
    public bool InTransaction => _transaction is not null;

    /// <summary>
    /// Gets a value indicating whether the connection is open: opened, and not closed or broken by
    /// the driver since.
    /// </summary>
    public bool IsOpen => _connection is { State: ConnectionState.Open };

    /// <summary>Creates a command on the connection, creating the connection without opening it.</summary>
    /// <returns>A command; <see cref="OpenFor(DbCommand)"/> prepares it for its execution.</returns>
    public DbCommand CreateCommand() => Created().CreateCommand();

    /// <summary>
    /// Creates a command and fills it, CPU only, disposing the command if its preparation fails, so
    /// the caller never leaks it. The lock and criteria paths use it; older paths still write the
    /// same guard by hand.
    /// </summary>
    /// <typeparam name="TState">What the preparation needs, passed by value so the delegate captures nothing.</typeparam>
    /// <param name="state">What the preparation needs.</param>
    /// <param name="prepare">Writes the text and the parameters of the new command.</param>
    /// <returns>The prepared command, owned by the caller.</returns>
    public DbCommand CreatePrepared<TState>(TState state, Action<DbCommand, TState> prepare)
    {
        var command = CreateCommand();

        try
        {
            prepare(command, state);

            return command;
        }
        catch
        {
            command.Dispose();

            throw;
        }
    }

    /// <summary>Creates a batch on the connection, creating the connection without opening it.</summary>
    /// <returns>A batch; <see cref="OpenFor(DbBatch)"/> prepares it for its execution.</returns>
    public DbBatch CreateBatch() => Created().CreateBatch();

    /// <summary>
    /// Opens the connection if no execution opened it yet, and enlists the command in the active
    /// transaction, if any. Called right before the command executes.
    /// </summary>
    /// <param name="command">A command this connection created.</param>
    /// <exception cref="InvalidOperationException">
    /// The connection opened and is no longer open.
    /// </exception>
    public void OpenFor(DbCommand command)
    {
        Open();
        command.Transaction = _transaction;
    }

    /// <summary>
    /// Opens the connection asynchronously if no execution opened it yet, and enlists the command
    /// in the active transaction, if any. Completes synchronously once the connection is open.
    /// </summary>
    /// <param name="command">A command this connection created.</param>
    /// <param name="cancellationToken">Cancels opening the connection.</param>
    /// <returns>A task that completes when the command can execute.</returns>
    /// <exception cref="InvalidOperationException">
    /// The connection opened and is no longer open.
    /// </exception>
    public ValueTask OpenForAsync(DbCommand command, CancellationToken cancellationToken)
    {
        if (!_opened)
        {
            return OpenThenEnlistAsync(command, cancellationToken);
        }

        OpenFor(command);

        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// Opens the connection if no execution opened it yet, and enlists the batch in the active
    /// transaction, if any. Called right before the batch executes.
    /// </summary>
    /// <param name="batch">A batch this connection created.</param>
    /// <exception cref="InvalidOperationException">
    /// The connection opened and is no longer open.
    /// </exception>
    public void OpenFor(DbBatch batch)
    {
        Open();
        batch.Transaction = _transaction;
    }

    /// <summary>
    /// Opens the connection asynchronously if no execution opened it yet, and enlists the batch in
    /// the active transaction, if any. Completes synchronously once the connection is open.
    /// </summary>
    /// <param name="batch">A batch this connection created.</param>
    /// <param name="cancellationToken">Cancels opening the connection.</param>
    /// <returns>A task that completes when the batch can execute.</returns>
    /// <exception cref="InvalidOperationException">
    /// The connection opened and is no longer open.
    /// </exception>
    public ValueTask OpenForAsync(DbBatch batch, CancellationToken cancellationToken)
    {
        if (!_opened)
        {
            return OpenThenEnlistAsync(batch, cancellationToken);
        }

        OpenFor(batch);

        return ValueTask.CompletedTask;
    }

    /// <summary>Begins the transaction the commands join until <see cref="Detach"/>.</summary>
    /// <returns>The driver transaction; the caller owns it (see the remarks on the class).</returns>
    /// <exception cref="InvalidOperationException">A transaction is already active.</exception>
    public DbTransaction BeginTransaction()
    {
        ThrowIfInTransaction();

        _transaction = Open().BeginTransaction();

        return _transaction;
    }

    /// <summary>Begins the transaction the commands join until <see cref="Detach"/>, asynchronously.</summary>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>The driver transaction; the caller owns it (see the remarks on the class).</returns>
    /// <exception cref="InvalidOperationException">A transaction is already active.</exception>
    public async ValueTask<DbTransaction> BeginTransactionAsync(CancellationToken cancellationToken)
    {
        ThrowIfInTransaction();

        var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);

        _transaction = await connection
            .BeginTransactionAsync(cancellationToken)
            .ConfigureAwait(false);

        return _transaction;
    }

    /// <summary>Stops enlisting commands in a transaction that ended. Its owner disposes it.</summary>
    /// <param name="transaction">The transaction that ended.</param>
    public void Detach(DbTransaction transaction)
    {
        if (ReferenceEquals(_transaction, transaction))
        {
            _transaction = null;
        }
    }

    /// <summary>Releases what this connection owns, according to its strategy.</summary>
    public abstract void Dispose();

    /// <summary>Releases what this connection owns, asynchronously, according to its strategy.</summary>
    /// <returns>A task that completes when everything it owns is released.</returns>
    public abstract ValueTask DisposeAsync();

    /// <summary>Creates the driver connection, unopened; called once, on first use.</summary>
    /// <returns>The connection; this object owns it from then on.</returns>
    protected abstract DbConnection CreateConnection();

    /// <summary>
    /// Marks the connection disposed and hands over what it held, so a strategy that owns them can
    /// release them and one that does not can drop them.
    /// </summary>
    /// <returns>The transaction and the connection this object held.</returns>
    protected (DbTransaction? Transaction, DbConnection? Connection) Detached()
    {
        var held = (_transaction, _connection);

        _disposed = true;
        _transaction = null;
        _connection = null;

        return held;
    }

    /// <summary>
    /// The connection, created on first use. After dispose it throws instead of creating a second
    /// one, which nothing would release.
    /// </summary>
    private DbConnection Created()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        return _connection ??= CreateConnection();
    }

    private DbConnection Open()
    {
        var connection = Created();

        if (_opened)
        {
            ThrowIfNoLongerOpen(connection);

            return connection;
        }

        connection.Open();
        _opened = true;

        return connection;
    }

    private async ValueTask<DbConnection> OpenAsync(CancellationToken cancellationToken)
    {
        var connection = Created();

        if (_opened)
        {
            ThrowIfNoLongerOpen(connection);

            return connection;
        }

        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        _opened = true;

        return connection;
    }

    /// <summary>
    /// The first open, awaited here rather than through <see cref="OpenAsync"/>, so the first
    /// execution of a session adds one state machine, not two.
    /// </summary>
    private async ValueTask OpenThenEnlistAsync(
        DbCommand command,
        CancellationToken cancellationToken
    )
    {
        await Created().OpenAsync(cancellationToken).ConfigureAwait(false);
        _opened = true;
        command.Transaction = _transaction;
    }

    /// <summary>The first open for a batch; see <see cref="OpenThenEnlistAsync(DbCommand, CancellationToken)"/>.</summary>
    private async ValueTask OpenThenEnlistAsync(DbBatch batch, CancellationToken cancellationToken)
    {
        await Created().OpenAsync(cancellationToken).ConfigureAwait(false);
        _opened = true;
        batch.Transaction = _transaction;
    }

    private void ThrowIfInTransaction()
    {
        if (_transaction is not null)
        {
            throw TransactionStillActive();
        }
    }

    /// <summary>The refusal to begin while a transaction of the session is active.</summary>
    /// <returns>The exception to throw.</returns>
    public static InvalidOperationException TransactionStillActive() =>
        new(
            "A transaction of this session is still active; commit, roll back or dispose it first."
        );

    private static void ThrowIfNoLongerOpen(DbConnection connection)
    {
        if (connection.State != ConnectionState.Open)
        {
            throw new InvalidOperationException(
                "The session's connection opened and is no longer open; a session never reopens it. Dispose the session and open a new one."
            );
        }
    }
}
