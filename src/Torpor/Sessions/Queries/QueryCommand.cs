using System;
using System.Data;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Connections;
using Torpor.Sessions.Transactions;

namespace Torpor.Sessions.Queries;

/// <summary>
/// Executes one statement on the session connection inside the native-statement I/O boundary
/// (ADR-0006, Decisions 10 and 12): it opens the connection at the first execution and enlists the
/// command (Decision 3), executes it, lets a materializer begin, reads the rows into it and closes
/// the reader. It owns the command from its construction and disposes it once the execution ends,
/// whatever happens, including a failure to open. It allocates nothing of its own.
/// </summary>
/// <remarks>
/// <para>
/// <b>The boundary.</b> Each driver I/O call (<c>ExecuteReader*</c>, <c>ExecuteNonQuery*</c>,
/// <c>Read*</c>, and the reader's <c>Dispose*</c>) sits in a <c>try</c> whose catch filter applies
/// the statement's <see cref="IStatementFailureReaction"/> and declines the exception, so the
/// exception propagates unchanged and the catch is never entered. Its body is empty, or a
/// <c>throw;</c> that never runs where the compiler needs a value definitely assigned. The async
/// flavours write the filters inside the method that awaits the driver, so the boundary adds no
/// state machine and no awaiter per call or per row. Opening the connection, preparing the
/// command, the last token check before the execution and the materializer's work are outside it.
/// </para>
/// <para>
/// <b>Closing the reader.</b> When reading or materializing failed, a close failure applies the
/// reaction and is swallowed, so the first failure propagates. When nothing failed before, a close
/// failure applies the reaction and propagates: a driver may report a later statement's server
/// error there.
/// </para>
/// <para>
/// <b>The reaction.</b> The entry points choose it: <see cref="Read{TResult, TMaterializer}"/>,
/// <see cref="ExecuteNonQuery()"/> and their async flavours tell the user's transaction (a
/// <c>SessionTransaction</c>, or the application's supplied one) that the call failed inside it
/// (<see cref="UserTransactionOnFailure"/>), read from the session when the failure
/// happens, so a transaction begun after the command was prepared is the one marked. The overloads
/// that take a reaction run the same sequence with another one.
/// </para>
/// <para>
/// <b>A reaction that covers the whole statement.</b> A reaction whose
/// <see cref="IStatementFailureReaction.CoversTheWholeStatement"/> is <see langword="true"/> (a
/// statement that may have written, such as <c>LockMode.Force</c>) also applies to what follows the
/// driver's invocation: the materializer, the reader's close, the result and the command's disposal.
/// What comes before the invocation (opening, enlisting, <c>Guard.Enter</c>, the last token check)
/// stays outside, as for every reaction, because nothing was sent. The extra filters read a
/// constant of the reaction type, so a reaction that does not opt in runs the code it always ran.
/// </para>
/// </remarks>
internal readonly struct QueryCommand
{
    private readonly SessionConnection _connection;
    private readonly DbCommand _command;
    private readonly IUserTransactionSource _transactions;

    /// <summary>Takes ownership of a prepared command of <paramref name="connection"/>.</summary>
    /// <param name="connection">The session connection that created the command.</param>
    /// <param name="command">The prepared command; disposed once the execution ends.</param>
    /// <param name="transactions">
    /// The source of the session's user transaction, read when a driver call fails.
    /// </param>
    public QueryCommand(
        SessionConnection connection,
        DbCommand command,
        IUserTransactionSource transactions
    )
    {
        _connection = connection;
        _command = command;
        _transactions = transactions;
    }

    /// <summary>
    /// Disposes the command of a statement that fails before it executes it (ADR-0006, Decision 3:
    /// the command is disposed exactly once, whatever happens). It does no I/O.
    /// </summary>
    public void Abandon() => _command.Dispose();

    /// <summary>Executes the command and reads its rows into <paramref name="materializer"/>.</summary>
    /// <typeparam name="TResult">The result of the execution.</typeparam>
    /// <typeparam name="TMaterializer">The materializer of the result's cardinality.</typeparam>
    /// <param name="materializer">The materializer; this call works on its own copy.</param>
    /// <param name="behavior">The behaviour of the reader.</param>
    /// <returns>The materializer's result.</returns>
    public TResult Read<TResult, TMaterializer>(
        TMaterializer materializer,
        CommandBehavior behavior
    )
        where TMaterializer : struct, IMaterializer<TResult> =>
        Read<TResult, TMaterializer, UserTransactionOnFailure>(
            materializer,
            new UserTransactionOnFailure(_transactions),
            behavior
        );

    /// <summary>
    /// Executes the command and reads its rows into <paramref name="materializer"/>, reacting to a
    /// failed driver call with <paramref name="reaction"/>.
    /// </summary>
    /// <typeparam name="TResult">The result of the execution.</typeparam>
    /// <typeparam name="TMaterializer">The materializer of the result's cardinality.</typeparam>
    /// <typeparam name="TReaction">The reaction to a failed driver call.</typeparam>
    /// <param name="materializer">The materializer; this call works on its own copy.</param>
    /// <param name="reaction">The reaction to a failed driver call.</param>
    /// <param name="behavior">The behaviour of the reader.</param>
    /// <returns>The materializer's result.</returns>
    public TResult Read<TResult, TMaterializer, TReaction>(
        TMaterializer materializer,
        TReaction reaction,
        CommandBehavior behavior
    )
        where TMaterializer : struct, IMaterializer<TResult>
        where TReaction : struct, IStatementFailureReaction
    {
        var command = _command;
        var driverInvoked = false;

        try
        {
            _connection.Guard.Enter();

            try
            {
                _connection.OpenFor(command);

                driverInvoked = true;
                _connection.BeginStatement(command);

                var reader = ExecuteReader(_connection, command, behavior, reaction);

                try
                {
                    try
                    {
                        var completed = false;

                        try
                        {
                            materializer.Begin(reader);

                            while (ReadRow(_connection, command, reader, reaction))
                            {
                                _connection.RowRead();

                                if (!materializer.Take(reader))
                                {
                                    break;
                                }
                            }

                            completed = true;
                        }
                        finally
                        {
                            Close(_connection, command, reader, reaction, completed);
                        }

                        _connection.EndStatement();
                    }
                    catch when (_connection.EndStatementBeforeClientFailure())
                    {
                        // Never entered: see EndStatementBeforeClientFailure.
                        throw;
                    }

                    // After the statement's end: what the materializer throws here (no unique row,
                    // a stale locked row) is not the statement's failure (ADR-0028, Decision 4).
                    return materializer.Result;
                }
                catch when (TReaction.CoversTheWholeStatement && reaction.DriverCallFailed())
                {
                    throw;
                }
            }
            finally
            {
                _connection.Guard.Exit();
            }
        }
        finally
        {
            DisposeCommand(command, reaction, driverInvoked);
        }
    }

    /// <summary>
    /// Executes the command and reads its rows into <paramref name="materializer"/>, asynchronously.
    /// </summary>
    /// <typeparam name="TResult">The result of the execution.</typeparam>
    /// <typeparam name="TMaterializer">The materializer of the result's cardinality.</typeparam>
    /// <param name="materializer">The materializer; this call works on its own copy.</param>
    /// <param name="behavior">The behaviour of the reader.</param>
    /// <param name="cancellationToken">Cancels opening, executing and reading.</param>
    /// <returns>The materializer's result.</returns>
    public ValueTask<TResult> ReadAsync<TResult, TMaterializer>(
        TMaterializer materializer,
        CommandBehavior behavior,
        CancellationToken cancellationToken
    )
        where TMaterializer : struct, IMaterializer<TResult> =>
        ReadAsync<TResult, TMaterializer, UserTransactionOnFailure>(
            materializer,
            new UserTransactionOnFailure(_transactions),
            behavior,
            cancellationToken
        );

    /// <summary>
    /// Executes the command and reads its rows into <paramref name="materializer"/>,
    /// asynchronously, reacting to a failed driver call with <paramref name="reaction"/>.
    /// </summary>
    /// <typeparam name="TResult">The result of the execution.</typeparam>
    /// <typeparam name="TMaterializer">The materializer of the result's cardinality.</typeparam>
    /// <typeparam name="TReaction">The reaction to a failed driver call.</typeparam>
    /// <param name="materializer">The materializer; this call works on its own copy.</param>
    /// <param name="reaction">The reaction to a failed driver call.</param>
    /// <param name="behavior">The behaviour of the reader.</param>
    /// <param name="cancellationToken">Cancels opening, executing and reading.</param>
    /// <returns>The materializer's result.</returns>
    public ValueTask<TResult> ReadAsync<TResult, TMaterializer, TReaction>(
        TMaterializer materializer,
        TReaction reaction,
        CommandBehavior behavior,
        CancellationToken cancellationToken
    )
        where TMaterializer : struct, IMaterializer<TResult>
        where TReaction : struct, IStatementFailureReaction =>
        ExecuteAndReadAsync<TResult, TMaterializer, TReaction>(
            _connection,
            _command,
            materializer,
            reaction,
            behavior,
            cancellationToken
        );

    /// <summary>Executes the command as a statement that returns no rows.</summary>
    /// <returns>The number of rows affected, as the driver reports it.</returns>
    public int ExecuteNonQuery() => ExecuteNonQuery(new UserTransactionOnFailure(_transactions));

    /// <summary>
    /// Executes the command as a statement that returns no rows, reacting to a failed driver call
    /// with <paramref name="reaction"/>.
    /// </summary>
    /// <typeparam name="TReaction">The reaction to a failed driver call.</typeparam>
    /// <param name="reaction">The reaction to a failed driver call.</param>
    /// <returns>The number of rows affected, as the driver reports it.</returns>
    public int ExecuteNonQuery<TReaction>(TReaction reaction)
        where TReaction : struct, IStatementFailureReaction
    {
        var command = _command;
        var driverInvoked = false;

        try
        {
            _connection.Guard.Enter();

            try
            {
                _connection.OpenFor(command);

                driverInvoked = true;
                _connection.BeginStatement(command);

                int affected;

                try
                {
                    try
                    {
                        affected = command.ExecuteNonQuery();
                    }
                    catch (Exception failure) when (_connection.FailStatement(command, failure))
                    {
                        // Never entered: FailStatement only observes (ADR-0028, Decision 1).
                        throw;
                    }
                }
                catch when (reaction.DriverCallFailed())
                {
                    throw;
                }

                _connection.EndStatement(affected);

                return affected;
            }
            finally
            {
                _connection.Guard.Exit();
            }
        }
        finally
        {
            DisposeCommand(command, reaction, driverInvoked);
        }
    }

    /// <summary>Executes the command as a statement that returns no rows, asynchronously.</summary>
    /// <param name="cancellationToken">Cancels opening and executing.</param>
    /// <returns>The number of rows affected, as the driver reports it.</returns>
    public ValueTask<int> ExecuteNonQueryAsync(CancellationToken cancellationToken) =>
        ExecuteNonQueryAsync(new UserTransactionOnFailure(_transactions), cancellationToken);

    /// <summary>
    /// Executes the command as a statement that returns no rows, asynchronously, reacting to a
    /// failed driver call with <paramref name="reaction"/>.
    /// </summary>
    /// <typeparam name="TReaction">The reaction to a failed driver call.</typeparam>
    /// <param name="reaction">The reaction to a failed driver call.</param>
    /// <param name="cancellationToken">Cancels opening and executing.</param>
    /// <returns>The number of rows affected, as the driver reports it.</returns>
    public ValueTask<int> ExecuteNonQueryAsync<TReaction>(
        TReaction reaction,
        CancellationToken cancellationToken
    )
        where TReaction : struct, IStatementFailureReaction =>
        ExecuteNonQueryAsync(_connection, _command, reaction, cancellationToken);

    /// <summary>
    /// The async sequence of
    /// <see cref="ReadAsync{TResult, TMaterializer, TReaction}(TMaterializer, TReaction, CommandBehavior, CancellationToken)"/>.
    /// It is static, disposes the command in a <c>finally</c> and returns the result after it, so
    /// its state machine holds each value once (no copy of this struct, no second reference to the
    /// command, no hoisted return value): a get by identifier that misses allocates less than the
    /// inline code it replaced.
    /// </summary>
    private static async ValueTask<TResult> ExecuteAndReadAsync<TResult, TMaterializer, TReaction>(
        SessionConnection connection,
        DbCommand command,
        TMaterializer materializer,
        TReaction reaction,
        CommandBehavior behavior,
        CancellationToken cancellationToken
    )
        where TMaterializer : struct, IMaterializer<TResult>
        where TReaction : struct, IStatementFailureReaction
    {
        EnterOrDispose(connection, command);

        var driverInvoked = false;

        try
        {
            await connection.OpenForAsync(command, cancellationToken).ConfigureAwait(false);

            // The last token check before any I/O, outside the boundary (ADR-0006, Decision 10): a
            // connection already open completes OpenForAsync without looking at the token.
            cancellationToken.ThrowIfCancellationRequested();

            driverInvoked = true;
            connection.BeginStatement(command);

            DbDataReader reader;

            try
            {
                try
                {
                    reader = await command
                        .ExecuteReaderAsync(behavior, cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (Exception failure) when (connection.FailStatement(command, failure))
                {
                    // Never entered: FailStatement only observes (ADR-0028, Decision 1).
                    throw;
                }
            }
            catch when (reaction.DriverCallFailed())
            {
                throw;
            }

            try
            {
                try
                {
                    var completed = false;

                    try
                    {
                        materializer.Begin(reader);

                        while (true)
                        {
                            bool hasRow;

                            try
                            {
                                try
                                {
                                    hasRow = await reader
                                        .ReadAsync(cancellationToken)
                                        .ConfigureAwait(false);
                                }
                                catch (Exception failure)
                                    when (connection.FailStatement(command, failure))
                                {
                                    // Never entered: FailStatement only observes (ADR-0028, Decision 1).
                                    throw;
                                }
                            }
                            catch when (reaction.DriverCallFailed())
                            {
                                throw;
                            }

                            if (!hasRow)
                            {
                                break;
                            }

                            connection.RowRead();

                            if (!materializer.Take(reader))
                            {
                                break;
                            }
                        }

                        completed = true;
                    }
                    finally
                    {
                        if (completed)
                        {
                            try
                            {
                                try
                                {
                                    await reader.DisposeAsync().ConfigureAwait(false);
                                }
                                catch (Exception failure)
                                    when (connection.FailStatement(command, failure))
                                {
                                    // Never entered: FailStatement only observes (ADR-0028, Decision 1).
                                }
                            }
                            catch when (reaction.DriverCallFailed())
                            {
                                // Never entered: see the remarks on the type.
                            }
                        }
                        else
                        {
                            try
                            {
                                await reader.DisposeAsync().ConfigureAwait(false);
                            }
                            catch (Exception)
                            {
                                // Swallowed on purpose: reading or materializing failed first, and that
                                // failure is the one to report. The close is still a failed driver call.
                                _ = reaction.DriverCallFailed();
                            }
                        }
                    }

                    connection.EndStatement();
                }
                catch when (connection.EndStatementBeforeClientFailure())
                {
                    // Never entered: see EndStatementBeforeClientFailure.
                    throw;
                }
            }
            catch when (TReaction.CoversTheWholeStatement && reaction.DriverCallFailed())
            {
                throw;
            }
        }
        finally
        {
            connection.Guard.Exit();

            try
            {
                await command.DisposeAsync().ConfigureAwait(false);
            }
            catch
                when (TReaction.CoversTheWholeStatement
                    && driverInvoked
                    && reaction.DriverCallFailed()
                )
            {
                // Never entered: see the remarks on the type.
            }
        }

        // After the statement's end: what the materializer throws here (no unique row, a stale
        // locked row) is not the statement's failure (ADR-0028, Decision 4).
        try
        {
            return materializer.Result;
        }
        catch when (TReaction.CoversTheWholeStatement && reaction.DriverCallFailed())
        {
            throw;
        }
    }

    /// <summary>
    /// The async sequence of
    /// <see cref="ExecuteNonQueryAsync{TReaction}(TReaction, CancellationToken)"/>, static for the
    /// reason given on <see cref="ExecuteAndReadAsync"/>.
    /// </summary>
    private static async ValueTask<int> ExecuteNonQueryAsync<TReaction>(
        SessionConnection connection,
        DbCommand command,
        TReaction reaction,
        CancellationToken cancellationToken
    )
        where TReaction : struct, IStatementFailureReaction
    {
        EnterOrDispose(connection, command);

        var driverInvoked = false;
        int affected;

        try
        {
            await connection.OpenForAsync(command, cancellationToken).ConfigureAwait(false);

            // The last token check before any I/O, outside the boundary (ADR-0006, Decision 10): a
            // connection already open completes OpenForAsync without looking at the token.
            cancellationToken.ThrowIfCancellationRequested();

            driverInvoked = true;
            connection.BeginStatement(command);

            try
            {
                try
                {
                    affected = await command
                        .ExecuteNonQueryAsync(cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (Exception failure) when (connection.FailStatement(command, failure))
                {
                    // Never entered: FailStatement only observes (ADR-0028, Decision 1).
                    throw;
                }
            }
            catch when (reaction.DriverCallFailed())
            {
                throw;
            }

            connection.EndStatement(affected);
        }
        finally
        {
            connection.Guard.Exit();

            try
            {
                await command.DisposeAsync().ConfigureAwait(false);
            }
            catch
                when (TReaction.CoversTheWholeStatement
                    && driverInvoked
                    && reaction.DriverCallFailed()
                )
            {
                // Never entered: see the remarks on the type.
            }
        }

        return affected;
    }

    /// <summary>
    /// Records that the statement starts executing; when another one is (a converter calling back
    /// into the session), the command never executes, so it is disposed here and the running
    /// statement's record is left as it is.
    /// </summary>
    private static void EnterOrDispose(SessionConnection connection, DbCommand command)
    {
        try
        {
            connection.Guard.Enter();
        }
        catch
        {
            command.Dispose();

            throw;
        }
    }

    /// <summary>
    /// Disposes the command, which ends the statement. A reaction that covers the whole statement
    /// also reacts to a failed disposal, once the driver was invoked.
    /// </summary>
    private static void DisposeCommand<TReaction>(
        DbCommand command,
        TReaction reaction,
        bool driverInvoked
    )
        where TReaction : struct, IStatementFailureReaction
    {
        try
        {
            command.Dispose();
        }
        catch
            when (TReaction.CoversTheWholeStatement && driverInvoked && reaction.DriverCallFailed())
        {
            throw;
        }
    }

    private static DbDataReader ExecuteReader<TReaction>(
        SessionConnection connection,
        DbCommand command,
        CommandBehavior behavior,
        TReaction reaction
    )
        where TReaction : struct, IStatementFailureReaction
    {
        try
        {
            try
            {
                return command.ExecuteReader(behavior);
            }
            catch (Exception failure) when (connection.FailStatement(command, failure))
            {
                // Never entered: FailStatement only observes (ADR-0028, Decision 1).
                throw;
            }
        }
        catch when (reaction.DriverCallFailed())
        {
            throw;
        }
    }

    private static bool ReadRow<TReaction>(
        SessionConnection connection,
        DbCommand command,
        DbDataReader reader,
        TReaction reaction
    )
        where TReaction : struct, IStatementFailureReaction
    {
        try
        {
            try
            {
                return reader.Read();
            }
            catch (Exception failure) when (connection.FailStatement(command, failure))
            {
                // Never entered: FailStatement only observes (ADR-0028, Decision 1).
                throw;
            }
        }
        catch when (reaction.DriverCallFailed())
        {
            throw;
        }
    }

    /// <summary>Closes the reader by the rules of the remarks on the type.</summary>
    /// <param name="connection">The connection, which observes a failed close as the statement's failure.</param>
    /// <param name="command">The statement's command.</param>
    /// <param name="reader">The reader.</param>
    /// <param name="reaction">The reaction to a failed close.</param>
    /// <param name="completed">Whether reading and materializing succeeded.</param>
    private static void Close<TReaction>(
        SessionConnection connection,
        DbCommand command,
        DbDataReader reader,
        TReaction reaction,
        bool completed
    )
        where TReaction : struct, IStatementFailureReaction
    {
        if (completed)
        {
            try
            {
                try
                {
                    reader.Dispose();
                }
                catch (Exception failure) when (connection.FailStatement(command, failure))
                {
                    // Never entered: FailStatement only observes (ADR-0028, Decision 1).
                }
            }
            catch when (reaction.DriverCallFailed())
            {
                // Never entered: see the remarks on the type.
            }

            return;
        }

        try
        {
            reader.Dispose();
        }
        catch (Exception)
        {
            // Swallowed on purpose: see ExecuteAndReadAsync.
            _ = reaction.DriverCallFailed();
        }
    }
}
