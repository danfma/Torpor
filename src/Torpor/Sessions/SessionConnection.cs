using System;
using System.Data;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;

namespace Torpor.Sessions;

/// <summary>
/// The connection of one session, opened from the data source on first use, and the driver
/// transaction its commands and batches join while one is active. It has a sync and an async
/// flavour of every member that may perform I/O.
/// </summary>
/// <remarks>
/// The caller that begins a transaction owns it: it ends it, detaches it and disposes it. As a
/// safeguard, a transaction still attached when the connection is disposed is disposed with it,
/// before the connection, so an owner that failed to end it cannot leak it.
/// </remarks>
internal sealed class SessionConnection : IDisposable, IAsyncDisposable
{
    private readonly DbDataSource _dataSource;

    private DbConnection? _connection;
    private DbTransaction? _transaction;

    public SessionConnection(DbDataSource dataSource) => _dataSource = dataSource;

    /// <summary>Gets a value indicating whether commands join a transaction.</summary>
    public bool InTransaction => _transaction is not null;

    /// <summary>
    /// Gets a value indicating whether the connection is open: opened, and not closed or broken by
    /// the driver since.
    /// </summary>
    public bool IsOpen => _connection is { State: ConnectionState.Open };

    /// <summary>Creates a command on the connection, opening it first if needed.</summary>
    /// <returns>A command that joins the active transaction, if any.</returns>
    public DbCommand CreateCommand() => Enlist(Open().CreateCommand());

    /// <summary>Creates a command on the connection, opening it asynchronously first if needed.</summary>
    /// <param name="cancellationToken">Cancels opening the connection.</param>
    /// <returns>A command that joins the active transaction, if any.</returns>
    public async ValueTask<DbCommand> CreateCommandAsync(CancellationToken cancellationToken)
    {
        var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);

        return Enlist(connection.CreateCommand());
    }

    /// <summary>Creates a batch on the connection, opening it first if needed.</summary>
    /// <returns>A batch that joins the active transaction, if any.</returns>
    public DbBatch CreateBatch() => Enlist(Open().CreateBatch());

    /// <summary>
    /// Creates a batch on the connection, opening it asynchronously first if needed.
    /// </summary>
    /// <param name="cancellationToken">Cancels opening the connection.</param>
    /// <returns>A batch that joins the active transaction, if any.</returns>
    public async ValueTask<DbBatch> CreateBatchAsync(CancellationToken cancellationToken)
    {
        var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);

        return Enlist(connection.CreateBatch());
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

    public void Dispose()
    {
        var transaction = _transaction;
        var connection = _connection;

        _transaction = null;
        _connection = null;

        try
        {
            transaction?.Dispose();
        }
        finally
        {
            connection?.Dispose();
        }
    }

    public async ValueTask DisposeAsync()
    {
        var transaction = _transaction;
        var connection = _connection;

        _transaction = null;
        _connection = null;

        try
        {
            if (transaction is not null)
            {
                await transaction.DisposeAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            if (connection is not null)
            {
                await connection.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    private DbConnection Open() => _connection ??= _dataSource.OpenConnection();

    private async ValueTask<DbConnection> OpenAsync(CancellationToken cancellationToken)
    {
        if (_connection is { } connection)
        {
            return connection;
        }

        _connection = await _dataSource
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        return _connection;
    }

    private DbCommand Enlist(DbCommand command)
    {
        try
        {
            command.Transaction = _transaction;
        }
        catch
        {
            command.Dispose();

            throw;
        }

        return command;
    }

    private DbBatch Enlist(DbBatch batch)
    {
        try
        {
            batch.Transaction = _transaction;
        }
        catch
        {
            batch.Dispose();

            throw;
        }

        return batch;
    }

    private void ThrowIfInTransaction()
    {
        if (_transaction is not null)
        {
            throw new InvalidOperationException(
                "A transaction of this session is still active; commit, roll back or dispose it first."
            );
        }
    }
}
