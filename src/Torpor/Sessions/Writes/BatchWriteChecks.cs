using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Tracking;

namespace Torpor.Sessions.Writes;

/// <summary>
/// The writes of one batch that need a look at their outcome, by their position in the batch: those
/// whose affected rows are checked (ADR-0010, Decision 3) and, when the execution reads versions,
/// those that return a database-generated version (ADR-0015, Decision 4). A batch with neither
/// allocates nothing. A mutable struct local to one execution.
/// </summary>
internal struct BatchWriteChecks
{
    private List<CheckedWrite>? _writes;
    private bool _checksRows;
    private bool _returnsVersions;

    /// <summary>Gets whether any write added to the batch must have its affected rows checked.</summary>
    public readonly bool HasAffectedRowChecks => _checksRows;

    /// <summary>Gets whether any write added to the batch returns a version the execution must read.</summary>
    public readonly bool ReadsVersions => _returnsVersions;

    /// <summary>Remembers a write added to the batch at a position, when its outcome must be looked at.</summary>
    /// <param name="position">The position of the write's command in the batch.</param>
    /// <param name="write">The write.</param>
    /// <param name="readsVersions">Whether the execution reads the versions writes return.</param>
    public void Note(int position, in PendingWrite write, bool readsVersions)
    {
        var checksRows = write.Tracker.ChecksRows(write.Kind);
        var returnsVersion = readsVersions && write.Tracker.ReturnsVersion(write.Kind);

        if (!checksRows && !returnsVersion)
        {
            return;
        }

        (_writes ??= []).Add(new CheckedWrite(position, write, checksRows, returnsVersion));
        _checksRows |= checksRows;
        _returnsVersions |= returnsVersion;
    }

    /// <summary>
    /// Reads the result set of each remembered write that returns a version, in batch order: the
    /// first from the current result set, each later one after <c>NextResult</c>. Once the reader has
    /// no more result sets, that write and every later one are recorded as not returned.
    /// </summary>
    /// <param name="reader">The reader of the executed batch.</param>
    public readonly void ReadVersions(DbDataReader reader)
    {
        if (_writes is null)
        {
            return;
        }

        var reading = false;
        var exhausted = false;

        foreach (ref var entry in CollectionsMarshal.AsSpan(_writes))
        {
            if (!entry.ReturnsVersion || exhausted)
            {
                continue;
            }

            if (reading && !reader.NextResult())
            {
                exhausted = true;

                continue;
            }

            reading = true;
            entry.Returned = reader.FieldCount == 1 && reader.Read();

            if (entry.Returned)
            {
                entry.Version = reader.GetFieldValue<uint>(0);
            }
        }
    }

    /// <summary>Reads the returned versions asynchronously; see <see cref="ReadVersions"/>.</summary>
    /// <param name="reader">The reader of the executed batch.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>A task that completes when every returning write is read.</returns>
    public readonly async ValueTask ReadVersionsAsync(
        DbDataReader reader,
        CancellationToken cancellationToken
    )
    {
        if (_writes is null)
        {
            return;
        }

        var reading = false;

        for (var index = 0; index < _writes.Count; index++)
        {
            if (!_writes[index].ReturnsVersion)
            {
                continue;
            }

            if (reading && !await reader.NextResultAsync(cancellationToken).ConfigureAwait(false))
            {
                return;
            }

            reading = true;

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
        if (_writes is null)
        {
            return;
        }

        foreach (ref var entry in CollectionsMarshal.AsSpan(_writes))
        {
            entry.Affected = batch.BatchCommands[entry.Position].RecordsAffected;
        }
    }

    /// <summary>
    /// Checks the outcome of each remembered write in batch order: its affected rows when they are
    /// checked, then the version it returned. The first failure wins.
    /// </summary>
    /// <exception cref="StaleObjectStateException">A checked write affected no row.</exception>
    /// <exception cref="InvalidOperationException">A write that must return a version returned none.</exception>
    public readonly void Verify()
    {
        if (_writes is null)
        {
            return;
        }

        foreach (var entry in _writes)
        {
            if (entry.ChecksRows)
            {
                entry.Write.Tracker.VerifyAffected(entry.Write, entry.Affected);
            }

            if (entry.ReturnsVersion)
            {
                entry.Write.Tracker.VerifyReturnedVersion(
                    entry.Write,
                    entry.Affected,
                    entry.Returned,
                    entry.Version
                );
            }
        }
    }

    private record struct CheckedWrite(
        int Position,
        PendingWrite Write,
        bool ChecksRows,
        bool ReturnsVersion
    )
    {
        public int Affected { get; set; }

        public bool Returned { get; set; }

        public uint Version { get; set; }
    }
}
