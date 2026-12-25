using System;
using System.Buffers;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;

namespace Torpor.Sessions.Writes;

/// <summary>
/// The writes of one batch that need a look at their outcome, by their position in the batch: those
/// whose affected rows are checked (ADR-0010, Decision 3), those that return a database-generated
/// version when the execution reads versions (ADR-0016, Decision 4), and those whose source reads
/// its own rows (<see cref="IReturnedRowsReader"/>). A batch with none of them allocates nothing. A
/// mutable struct local to one execution.
/// </summary>
/// <remarks>
/// The remembered writes live in an array rented from the shared pool, which the execution gives
/// back with <see cref="Release"/> once it has verified them: a batch of versioned updates would
/// otherwise grow a list of about a hundred bytes per write on every flush (benchmark note 0014).
/// The execution that owns the struct releases it in a `finally`; only <see cref="Note"/> and
/// <see cref="Release"/> change which array the struct holds, so a copy passed to a read-only member
/// never owns it, and releasing twice does nothing.
/// </remarks>
internal struct BatchWriteChecks
{
    private const int InitialCapacity = 16;

    private CheckedWrite[]? _writes;
    private int _count;
    private bool _checksRows;
    private bool _returnsRows;

    /// <summary>Gets whether any write added to the batch must have its affected rows checked.</summary>
    public readonly bool HasAffectedRowChecks => _checksRows;

    /// <summary>
    /// Gets whether any write added to the batch returns rows the execution must read: a version,
    /// or rows its source reads itself.
    /// </summary>
    public readonly bool ReadsRows => _returnsRows;

    /// <summary>Remembers a write added to the batch at a position, when its outcome must be looked at.</summary>
    /// <param name="position">The position of the write's command in the batch.</param>
    /// <param name="write">The write.</param>
    /// <param name="readsVersions">Whether the execution reads the versions writes return.</param>
    public void Note(int position, in PendingWrite write, bool readsVersions)
    {
        var checksRows = write.Kind.ChecksRows();
        var returnsVersion = readsVersions && write.Source.ReturnsVersion(write.Kind);
        var returnsRows = ReturnedVersion.ReturnsRows(write, readsVersions);

        if (!checksRows && !returnsRows)
        {
            return;
        }

        Append(new CheckedWrite(position, write, checksRows, returnsVersion, returnsRows));
        _checksRows |= checksRows;
        _returnsRows |= returnsRows;
    }

    /// <summary>
    /// Gives the rented array back to the pool, once the execution is done with the remembered
    /// writes. The struct is empty afterwards, flags included; releasing twice, or a batch that remembered nothing,
    /// does nothing.
    /// </summary>
    public void Release()
    {
        if (_writes is not { } writes)
        {
            return;
        }

        // Cleared, so a pooled array does not keep the trackers of a finished flush alive.
        ArrayPool<CheckedWrite>.Shared.Return(writes, clearArray: true);
        _writes = null;
        _count = 0;
        _checksRows = false;
        _returnsRows = false;
    }

    /// <summary>
    /// Reads the result set of each remembered write that returns rows, in batch order: the
    /// first from the current result set, each later one after <c>NextResult</c>. Once the reader has
    /// no more result sets, that write and every later one are recorded as not returned.
    /// </summary>
    /// <param name="reader">The reader of the executed batch.</param>
    public readonly void ReadResults(DbDataReader reader)
    {
        var reading = false;

        for (var index = 0; index < _count; index++)
        {
            if (!_writes![index].ReturnsRows)
            {
                continue;
            }

            if (reading && !reader.NextResult())
            {
                return;
            }

            reading = true;

            var source = _writes[index].Write.Source;

            if (source is IReturnedRowsReader rows)
            {
                rows.ReadRows(reader);
                _writes[index] = _writes[index] with { Returned = true };

                continue;
            }

            var returned = reader.FieldCount == 1 && reader.Read();

            _writes[index] = _writes[index] with
            {
                Returned = returned,
                Version = returned ? reader.GetFieldValue<uint>(0) : 0,
            };
        }
    }

    /// <summary>Reads the returned rows asynchronously; see <see cref="ReadResults"/>.</summary>
    /// <param name="reader">The reader of the executed batch.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>A task that completes when every returning write is read.</returns>
    public readonly async ValueTask ReadResultsAsync(
        DbDataReader reader,
        CancellationToken cancellationToken
    )
    {
        var reading = false;

        for (var index = 0; index < _count; index++)
        {
            if (!_writes![index].ReturnsRows)
            {
                continue;
            }

            if (reading && !await reader.NextResultAsync(cancellationToken).ConfigureAwait(false))
            {
                return;
            }

            reading = true;

            var source = _writes[index].Write.Source;

            if (source is IReturnedRowsReader rows)
            {
                await rows.ReadRowsAsync(reader, cancellationToken).ConfigureAwait(false);
                _writes[index] = _writes[index] with { Returned = true };

                continue;
            }

            var returned =
                reader.FieldCount == 1
                && await reader.ReadAsync(cancellationToken).ConfigureAwait(false);

            _writes[index] = _writes[index] with
            {
                Returned = returned,
                Version = returned ? reader.GetFieldValue<uint>(0) : 0,
            };
        }
    }

    /// <summary>Copies the rows each remembered command of an executed batch affected.</summary>
    /// <param name="batch">The batch, executed; read before it is disposed.</param>
    public readonly void CaptureAffected(DbBatch batch)
    {
        for (var index = 0; index < _count; index++)
        {
            _writes![index] = _writes[index] with
            {
                Affected = batch.BatchCommands[_writes[index].Position].RecordsAffected,
            };
        }
    }

    /// <summary>
    /// Checks the outcome of each remembered write in batch order: its affected rows when they are
    /// checked, then the version it returned. The first failure wins.
    /// </summary>
    /// <exception cref="StaleObjectStateException">A checked write affected no row.</exception>
    /// <exception cref="InvalidOperationException">A write that must return a version returned none, or its converter threw.</exception>
    public readonly void Verify()
    {
        for (var index = 0; index < _count; index++)
        {
            var entry = _writes![index];

            if (entry.ChecksRows)
            {
                entry.Write.Source.VerifyAffected(entry.Write, entry.Affected);
            }

            if (entry.ReturnsVersion)
            {
                entry.Write.Source.VerifyReturnedVersion(
                    entry.Write,
                    entry.Affected,
                    entry.Returned,
                    entry.Version
                );
            }
        }
    }

    private void Append(in CheckedWrite entry)
    {
        if (_writes is null)
        {
            _writes = ArrayPool<CheckedWrite>.Shared.Rent(InitialCapacity);
        }
        else if (_count == _writes.Length)
        {
            Grow();
        }

        _writes[_count++] = entry;
    }

    private void Grow()
    {
        var larger = ArrayPool<CheckedWrite>.Shared.Rent(_writes!.Length * 2);

        Array.Copy(_writes, larger, _count);
        ArrayPool<CheckedWrite>.Shared.Return(_writes, clearArray: true);
        _writes = larger;
    }

    private record struct CheckedWrite(
        int Position,
        PendingWrite Write,
        bool ChecksRows,
        bool ReturnsVersion,
        bool ReturnsRows
    )
    {
        public int Affected { get; set; }

        public bool Returned { get; set; }

        public uint Version { get; set; }
    }
}
