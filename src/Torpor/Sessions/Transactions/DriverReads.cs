using System.Data;
using System.Data.Common;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace Torpor.Sessions.Transactions;

/// <summary>
/// The driver I/O calls of a read: executing the reader, reading a row and closing the reader. An
/// exception that escapes one of them, whatever its type, makes the user's transaction
/// rollback-only (ADR-0006, Decision 10): the database may already have aborted it.
/// </summary>
/// <remarks>
/// <para>
/// Only these calls count. A failure before them (a usage error, the token check, preparing the
/// command) or between them (hydration, a converter, a typed getter) is client-side and leaves the
/// transaction committable. Outside a transaction, a failure marks nothing.
/// </para>
/// <para>
/// A struct with one read-only reference, created per read, so it allocates nothing. The async
/// calls use the pooling builder, so awaiting one that does not complete synchronously does not
/// allocate a state machine of its own on top of the caller's.
/// </para>
/// </remarks>
internal readonly struct DriverReads
{
    private readonly SessionTransaction? _transaction;

    /// <summary>Initializes the reads of one operation.</summary>
    /// <param name="transaction">The user's transaction, or <see langword="null"/> outside one.</param>
    public DriverReads(SessionTransaction? transaction) => _transaction = transaction;

    /// <summary>Executes the command's reader.</summary>
    public DbDataReader ExecuteReader(DbCommand command, CommandBehavior behavior)
    {
        try
        {
            return command.ExecuteReader(behavior);
        }
        catch
        {
            Fail();

            throw;
        }
    }

    /// <summary>Executes the command's reader, asynchronously.</summary>
    [AsyncMethodBuilder(typeof(PoolingAsyncValueTaskMethodBuilder<>))]
    public async ValueTask<DbDataReader> ExecuteReaderAsync(
        DbCommand command,
        CommandBehavior behavior,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return await command
                .ExecuteReaderAsync(behavior, cancellationToken)
                .ConfigureAwait(false);
        }
        catch
        {
            Fail();

            throw;
        }
    }

    /// <summary>Advances the reader to its next row.</summary>
    /// <returns><see langword="true"/> if the reader is on a row.</returns>
    public bool Read(DbDataReader reader)
    {
        try
        {
            return reader.Read();
        }
        catch
        {
            Fail();

            throw;
        }
    }

    /// <summary>Advances the reader to its next row, asynchronously.</summary>
    /// <returns><see langword="true"/> if the reader is on a row.</returns>
    [AsyncMethodBuilder(typeof(PoolingAsyncValueTaskMethodBuilder<>))]
    public async ValueTask<bool> ReadAsync(DbDataReader reader, CancellationToken cancellationToken)
    {
        try
        {
            return await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            Fail();

            throw;
        }
    }

    /// <summary>
    /// Closes the reader by disposing it. The driver may consume the rest of the result here, and
    /// surface a server error from it.
    /// </summary>
    public void Close(DbDataReader reader)
    {
        try
        {
            reader.Dispose();
        }
        catch
        {
            Fail();

            throw;
        }
    }

    /// <summary>Closes the reader, asynchronously; see <see cref="Close"/>.</summary>
    [AsyncMethodBuilder(typeof(PoolingAsyncValueTaskMethodBuilder))]
    public async ValueTask CloseAsync(DbDataReader reader)
    {
        try
        {
            await reader.DisposeAsync().ConfigureAwait(false);
        }
        catch
        {
            Fail();

            throw;
        }
    }

    private void Fail() => _transaction?.MarkRollbackOnly();
}
