using System;
using System.Buffers;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Connections;
using Torpor.Sessions.Writes;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Stateless;

/// <summary>
/// Executes a multi-row stateless <c>UpdateMultiple</c> call as one column-array <c>UPDATE</c>
/// command inside a transaction (the user's, or the implicit one started after binding succeeds),
/// verifying stale rows before returned-version converters and before commit. Falls back cleanly
/// by returning <see langword="false"/> when the driver rejects column-array binding locally before
/// returning a reader.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="IWriteTarget.BeforeSend"/> is intentionally withheld while catching
/// <see cref="InvalidCastException"/> and <see cref="NotSupportedException"/> from
/// <see cref="DbCommand.ExecuteReader()"/> / <see cref="DbCommand.ExecuteReaderAsync(CancellationToken)"/>,
/// because Npgsql raises <see cref="InvalidCastException"/> locally during parameter serialization
/// (before writing anything to the wire) when <c>EnableArrays()</c> is missing, and
/// <see cref="Torpor"/> stays decoupled from Npgsql without scraping exception messages.
/// </para>
/// <para>
/// Residual caveat: a custom <see cref="DbCommand"/> wrapper or interceptor that throws
/// <see cref="InvalidCastException"/> or <see cref="NotSupportedException"/> <em>after</em> sending
/// bytes to the server would trigger fallback and re-execution.
/// </para>
/// </remarks>
internal static class ColumnArrayUpdateExecution
{
    public static bool TryExecute(
        IWriteTarget target,
        DbDataSource dataSource,
        IColumnArrayBinder arrayBinder,
        IColumnArrayUpdateSource source
    )
    {
        var count = source.Count;
        var returnsVersion = source.ReturnsVersion(WriteKind.Update);
        var connection = target.Connection;
        var lease = default(ColumnSliceLease);

        try
        {
            using var command = connection.CreateCommand();

            lease = source.PrepareColumnArrayUpdate(command, arrayBinder, target.Binder);

            target.ImplicitTransaction.EnsureStarted();
            connection.OpenFor(command);
            connection.BeginStatement(command);

            var reader = TryExecuteReader(target, dataSource, command, source);

            if (reader is null)
            {
                return false;
            }

            target.BeforeSend();
            ReadAndVerify(connection, command, reader, source, count, returnsVersion);

            return true;
        }
        finally
        {
            lease.Dispose();
        }
    }

    public static async ValueTask<bool> TryExecuteAsync(
        IWriteTarget target,
        DbDataSource dataSource,
        IColumnArrayBinder arrayBinder,
        IColumnArrayUpdateSource source,
        CancellationToken cancellationToken
    )
    {
        var count = source.Count;
        var returnsVersion = source.ReturnsVersion(WriteKind.Update);
        var connection = target.Connection;
        var lease = default(ColumnSliceLease);

        try
        {
            var command = connection.CreateCommand();

            await using (command.ConfigureAwait(false))
            {
                lease = source.PrepareColumnArrayUpdate(command, arrayBinder, target.Binder);

                await target
                    .ImplicitTransaction.EnsureStartedAsync(cancellationToken)
                    .ConfigureAwait(false);

                await connection.OpenForAsync(command, cancellationToken).ConfigureAwait(false);
                connection.BeginStatement(command);

                var reader = await TryExecuteReaderAsync(
                        target,
                        dataSource,
                        command,
                        source,
                        cancellationToken
                    )
                    .ConfigureAwait(false);

                if (reader is null)
                {
                    return false;
                }

                target.BeforeSend();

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
        finally
        {
            lease.Dispose();
        }
    }

    private static DbDataReader? TryExecuteReader(
        IWriteTarget target,
        DbDataSource dataSource,
        DbCommand command,
        IColumnArrayUpdateSource source
    )
    {
        try
        {
            return command.ExecuteReader();
        }
        catch (Exception failure) when (failure is InvalidCastException or NotSupportedException)
        {
            target.Connection.CancelUnsentStatement();
            source.DisableColumnArrayUpdateFor(dataSource);

            return null;
        }
        catch (Exception failure) when (FailAfterMarkSent(target, command, failure))
        {
            throw;
        }
    }

    private static async ValueTask<DbDataReader?> TryExecuteReaderAsync(
        IWriteTarget target,
        DbDataSource dataSource,
        DbCommand command,
        IColumnArrayUpdateSource source,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception failure) when (failure is InvalidCastException or NotSupportedException)
        {
            target.Connection.CancelUnsentStatement();
            source.DisableColumnArrayUpdateFor(dataSource);

            return null;
        }
        catch (Exception failure) when (FailAfterMarkSent(target, command, failure))
        {
            throw;
        }
    }

    private static void ReadAndVerify(
        SessionConnection connection,
        DbCommand command,
        DbDataReader reader,
        IColumnArrayUpdateSource source,
        int count,
        bool returnsVersion
    )
    {
        var matched = ArrayPool<byte>.Shared.Rent(count);
        var versions = returnsVersion ? ArrayPool<uint>.Shared.Rent(count) : null;
        var matchedCount = 0;
        var missingVersion = false;
        var hasAnyIndex = false;

        matched.AsSpan(0, count).Clear();

        try
        {
            try
            {
                while (true)
                {
                    var row = ReadNextRow(connection, command, reader, count, returnsVersion);

                    if (!row.HasRow)
                    {
                        break;
                    }

                    if (row.MissingVersion)
                    {
                        missingVersion = true;

                        if (!row.HasIndex)
                        {
                            matchedCount++;

                            continue;
                        }
                    }

                    hasAnyIndex = true;

                    if (!row.MissingVersion && versions is not null && matched[row.Index] != 0)
                    {
                        var failure = new InvalidOperationException(
                            $"The column-array update returned duplicate ordinal {row.Index + 1}."
                        );

                        connection.FailStatement(command, failure);

                        throw failure;
                    }

                    if (matched[row.Index] == 0)
                    {
                        matched[row.Index] = 1;
                        matchedCount++;
                    }

                    if (!row.MissingVersion && versions is not null)
                    {
                        versions[row.Index] = row.Version;
                    }
                }
            }
            catch
            {
                DisposeQuietly(reader);

                throw;
            }

            try
            {
                reader.Dispose();
            }
            catch (Exception failure) when (connection.FailStatement(command, failure))
            {
                throw;
            }

            connection.EndStatement(matchedCount);

            VerifyOutcome(
                source,
                matched,
                versions,
                count,
                matchedCount,
                missingVersion,
                hasAnyIndex
            );
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(matched, clearArray: false);

            if (versions is not null)
            {
                ArrayPool<uint>.Shared.Return(versions, clearArray: false);
            }
        }
    }

    private static async ValueTask ReadAndVerifyAsync(
        SessionConnection connection,
        DbCommand command,
        DbDataReader reader,
        IColumnArrayUpdateSource source,
        int count,
        bool returnsVersion,
        CancellationToken cancellationToken
    )
    {
        var matched = ArrayPool<byte>.Shared.Rent(count);
        var versions = returnsVersion ? ArrayPool<uint>.Shared.Rent(count) : null;
        var matchedCount = 0;
        var missingVersion = false;
        var hasAnyIndex = false;

        matched.AsSpan(0, count).Clear();

        try
        {
            try
            {
                while (true)
                {
                    var row = await ReadNextRowAsync(
                            connection,
                            command,
                            reader,
                            count,
                            returnsVersion,
                            cancellationToken
                        )
                        .ConfigureAwait(false);

                    if (!row.HasRow)
                    {
                        break;
                    }

                    if (row.MissingVersion)
                    {
                        missingVersion = true;

                        if (!row.HasIndex)
                        {
                            matchedCount++;

                            continue;
                        }
                    }

                    hasAnyIndex = true;

                    if (!row.MissingVersion && versions is not null && matched[row.Index] != 0)
                    {
                        var failure = new InvalidOperationException(
                            $"The column-array update returned duplicate ordinal {row.Index + 1}."
                        );

                        connection.FailStatement(command, failure);

                        throw failure;
                    }

                    if (matched[row.Index] == 0)
                    {
                        matched[row.Index] = 1;
                        matchedCount++;
                    }

                    if (!row.MissingVersion && versions is not null)
                    {
                        versions[row.Index] = row.Version;
                    }
                }
            }
            catch
            {
                await DisposeQuietlyAsync(reader).ConfigureAwait(false);

                throw;
            }

            try
            {
                await reader.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception failure) when (connection.FailStatement(command, failure))
            {
                throw;
            }

            connection.EndStatement(matchedCount);

            VerifyOutcome(
                source,
                matched,
                versions,
                count,
                matchedCount,
                missingVersion,
                hasAnyIndex
            );
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(matched, clearArray: false);

            if (versions is not null)
            {
                ArrayPool<uint>.Shared.Return(versions, clearArray: false);
            }
        }
    }

    private static ReturnedRow ReadNextRow(
        SessionConnection connection,
        DbCommand command,
        DbDataReader reader,
        int count,
        bool returnsVersion
    )
    {
        try
        {
            if (!reader.Read())
            {
                return default;
            }

            return ReadRowValues(reader, count, returnsVersion);
        }
        catch (Exception failure) when (connection.FailStatement(command, failure))
        {
            throw;
        }
    }

    private static async ValueTask<ReturnedRow> ReadNextRowAsync(
        SessionConnection connection,
        DbCommand command,
        DbDataReader reader,
        int count,
        bool returnsVersion,
        CancellationToken cancellationToken
    )
    {
        try
        {
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return default;
            }

            return ReadRowValues(reader, count, returnsVersion);
        }
        catch (Exception failure) when (connection.FailStatement(command, failure))
        {
            throw;
        }
    }

    private static ReturnedRow ReadRowValues(DbDataReader reader, int count, bool returnsVersion)
    {
        if (returnsVersion && reader.FieldCount < 2)
        {
            return reader.FieldCount >= 1
                ? new ReturnedRow(
                    HasRow: true,
                    MissingVersion: true,
                    HasIndex: true,
                    ReadOrdinalIndex(reader, count),
                    Version: 0u
                )
                : new ReturnedRow(
                    HasRow: true,
                    MissingVersion: true,
                    HasIndex: false,
                    Index: 0,
                    Version: 0u
                );
        }

        var index = ReadOrdinalIndex(reader, count);
        var version = returnsVersion ? reader.GetFieldValue<uint>(1) : 0u;

        return new ReturnedRow(HasRow: true, MissingVersion: false, HasIndex: true, index, version);
    }

    private static void VerifyOutcome(
        IColumnArrayUpdateSource source,
        byte[] matched,
        uint[]? versions,
        int count,
        int matchedCount,
        bool missingVersion,
        bool hasAnyIndex
    )
    {
        // When FieldCount == 0 there are no ordinals at all, so report the missing version instead
        // of fabricating a stale failure for input position 0.
        if (missingVersion && !hasAnyIndex)
        {
            throw source.MissingColumnArrayVersion(matchedCount);
        }

        // Attribute stale rows in input order before missing-version checks or returned-version
        // converters, matching BatchWriteChecks.Verify().
        if (matchedCount < count)
        {
            for (var index = 0; index < count; index++)
            {
                if (matched[index] == 0)
                {
                    throw source.StaleAt(index);
                }
            }
        }

        if (missingVersion)
        {
            throw source.MissingColumnArrayVersion(matchedCount);
        }

        if (versions is null)
        {
            return;
        }

        for (var index = 0; index < count; index++)
        {
            source.RecordColumnArrayReturnedVersion(index, versions[index]);
        }
    }

    private static int ReadOrdinalIndex(DbDataReader reader, int count)
    {
        var ordinal = reader.GetInt64(0);

        if (ordinal < 1 || ordinal > count)
        {
            throw new InvalidOperationException(
                $"The column-array update returned ordinal {ordinal}, outside the expected range 1..{count}."
            );
        }

        return (int)(ordinal - 1);
    }

    private static bool FailAfterMarkSent(IWriteTarget target, DbCommand command, Exception failure)
    {
        target.BeforeSend();

        return target.Connection.FailStatement(command, failure);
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

    private readonly record struct ReturnedRow(
        bool HasRow,
        bool MissingVersion,
        bool HasIndex,
        int Index,
        uint Version
    );
}
