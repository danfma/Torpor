using System;
using System.Buffers;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Connections;
using Torpor.Sessions.Transactions;
using Torpor.Sessions.Writes;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Stateless;

/// <summary>
/// Executes a multi-row stateless <c>UpdateMultiple</c> call as one <c>UPDATE ... FROM unnest(...)</c>
/// command inside a transaction (the user's, or the implicit one started after binding succeeds),
/// verifying returned ordinals and generated versions before commit. Falls back cleanly by returning
/// <see langword="false"/> when the driver rejects column-array binding locally before returning a
/// reader.
/// </summary>
internal static class UnnestUpdateExecution
{
    public static bool TryExecute(
        SessionConnection connection,
        ImplicitTransaction implicitTransaction,
        IParameterBinder binder,
        IColumnArrayBinder arrayBinder,
        Action beforeSend,
        StatelessWrites source
    )
    {
        var count = source.Count;
        var returnsVersion = source.ReturnsVersion(WriteKind.Update);

        using var command = connection.CreateCommand();
        using var lease = source.PrepareUnnestUpdate(command, arrayBinder, binder);

        implicitTransaction.EnsureStarted();
        connection.OpenFor(command);
        connection.BeginStatement(command);

        DbDataReader reader;

        try
        {
            reader = command.ExecuteReader();
        }
        catch (Exception failure) when (failure is InvalidCastException or NotSupportedException)
        {
            connection.CancelUnsentStatement();
            source.DisableUnnestUpdate();

            return false;
        }
        catch (Exception failure) when (FailAfterMarkSent(beforeSend, connection, command, failure))
        {
            throw;
        }

        beforeSend();
        ReadAndVerify(connection, command, reader, source, count, returnsVersion);

        return true;
    }

    public static async ValueTask<bool> TryExecuteAsync(
        SessionConnection connection,
        ImplicitTransaction implicitTransaction,
        IParameterBinder binder,
        IColumnArrayBinder arrayBinder,
        Action beforeSend,
        StatelessWrites source,
        CancellationToken cancellationToken
    )
    {
        var count = source.Count;
        var returnsVersion = source.ReturnsVersion(WriteKind.Update);
        var command = connection.CreateCommand();

        await using (command.ConfigureAwait(false))
        {
            using var lease = source.PrepareUnnestUpdate(command, arrayBinder, binder);

            await implicitTransaction.EnsureStartedAsync(cancellationToken).ConfigureAwait(false);
            await connection.OpenForAsync(command, cancellationToken).ConfigureAwait(false);
            connection.BeginStatement(command);

            DbDataReader reader;

            try
            {
                reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception failure)
                when (failure is InvalidCastException or NotSupportedException)
            {
                connection.CancelUnsentStatement();
                source.DisableUnnestUpdate();

                return false;
            }
            catch (Exception failure)
                when (FailAfterMarkSent(beforeSend, connection, command, failure))
            {
                throw;
            }

            beforeSend();
            await ReadAndVerifyAsync(
                    connection,
                    command,
                    reader,
                    source,
                    count,
                    returnsVersion,
                    cancellationToken
                )
                .ConfigureAwait(false);

            return true;
        }
    }

    private static void ReadAndVerify(
        SessionConnection connection,
        DbCommand command,
        DbDataReader reader,
        StatelessWrites source,
        int count,
        bool returnsVersion
    )
    {
        var matched = ArrayPool<byte>.Shared.Rent(count);
        var matchedCount = 0;

        matched.AsSpan(0, count).Clear();

        try
        {
            var missingVersion = false;

            try
            {
                while (true)
                {
                    bool hasRow;
                    int index;
                    var version = 0u;

                    try
                    {
                        hasRow = reader.Read();

                        if (!hasRow)
                        {
                            break;
                        }

                        if (returnsVersion && reader.FieldCount < 2)
                        {
                            missingVersion = true;

                            break;
                        }

                        index = ReadOrdinalIndex(reader, count);

                        if (returnsVersion)
                        {
                            version = ReadVersion(reader);
                        }
                    }
                    catch (Exception failure) when (connection.FailStatement(command, failure))
                    {
                        throw;
                    }

                    if (matched[index] == 0)
                    {
                        matched[index] = 1;
                        matchedCount++;
                    }

                    if (returnsVersion)
                    {
                        try
                        {
                            source.RecordUnnestReturnedVersion(index, version);
                        }
                        catch when (connection.EndStatementBeforeClientFailure())
                        {
                            throw;
                        }
                    }
                }
            }
            catch
            {
                DisposeQuietly(reader);

                throw;
            }

            reader.Dispose();
            connection.EndStatement(matchedCount);

            if (missingVersion)
            {
                throw source.MissingUnnestVersion(matchedCount);
            }

            ThrowIfAnyUnmatched(matched, count, matchedCount, source);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(matched, clearArray: false);
        }
    }

    private static async ValueTask ReadAndVerifyAsync(
        SessionConnection connection,
        DbCommand command,
        DbDataReader reader,
        StatelessWrites source,
        int count,
        bool returnsVersion,
        CancellationToken cancellationToken
    )
    {
        var matched = ArrayPool<byte>.Shared.Rent(count);
        var matchedCount = 0;

        matched.AsSpan(0, count).Clear();

        try
        {
            var missingVersion = false;

            try
            {
                while (true)
                {
                    bool hasRow;
                    int index;
                    var version = 0u;

                    try
                    {
                        hasRow = await reader.ReadAsync(cancellationToken).ConfigureAwait(false);

                        if (!hasRow)
                        {
                            break;
                        }

                        if (returnsVersion && reader.FieldCount < 2)
                        {
                            missingVersion = true;

                            break;
                        }

                        index = ReadOrdinalIndex(reader, count);

                        if (returnsVersion)
                        {
                            version = ReadVersion(reader);
                        }
                    }
                    catch (Exception failure) when (connection.FailStatement(command, failure))
                    {
                        throw;
                    }

                    if (matched[index] == 0)
                    {
                        matched[index] = 1;
                        matchedCount++;
                    }

                    if (returnsVersion)
                    {
                        try
                        {
                            source.RecordUnnestReturnedVersion(index, version);
                        }
                        catch when (connection.EndStatementBeforeClientFailure())
                        {
                            throw;
                        }
                    }
                }
            }
            catch
            {
                await DisposeQuietlyAsync(reader).ConfigureAwait(false);

                throw;
            }

            await reader.DisposeAsync().ConfigureAwait(false);
            connection.EndStatement(matchedCount);

            if (missingVersion)
            {
                throw source.MissingUnnestVersion(matchedCount);
            }

            ThrowIfAnyUnmatched(matched, count, matchedCount, source);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(matched, clearArray: false);
        }
    }

    private static int ReadOrdinalIndex(DbDataReader reader, int count)
    {
        var ordinal = reader.GetInt64(0);

        if (ordinal < 1 || ordinal > count)
        {
            throw new InvalidOperationException(
                $"The unnest update returned ordinal {ordinal}, outside the expected range 1..{count}."
            );
        }

        return (int)(ordinal - 1);
    }

    private static uint ReadVersion(DbDataReader reader)
    {
        var fieldType = reader.GetFieldType(1);

        if (fieldType == typeof(uint))
        {
            return reader.GetFieldValue<uint>(1);
        }

        return fieldType == typeof(int)
            ? unchecked((uint)reader.GetInt32(1))
            : checked((uint)reader.GetInt64(1));
    }

    private static void ThrowIfAnyUnmatched(
        byte[] matched,
        int count,
        int matchedCount,
        StatelessWrites source
    )
    {
        if (matchedCount >= count)
        {
            return;
        }

        for (var index = 0; index < count; index++)
        {
            if (matched[index] == 0)
            {
                throw source.StaleAt(index);
            }
        }
    }

    private static bool FailAfterMarkSent(
        Action beforeSend,
        SessionConnection connection,
        DbCommand command,
        Exception failure
    )
    {
        beforeSend();

        return connection.FailStatement(command, failure);
    }

    private static void DisposeQuietly(DbDataReader reader)
    {
        try
        {
            reader.Dispose();
        }
        catch
        {
            // Best-effort: the read's own failure is about to propagate.
        }
    }

    private static async ValueTask DisposeQuietlyAsync(DbDataReader reader)
    {
        try
        {
            await reader.DisposeAsync().ConfigureAwait(false);
        }
        catch
        {
            // Best-effort: the read's own failure is about to propagate.
        }
    }
}
