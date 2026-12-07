using System.Collections.Generic;
using System.Data.Common;
using Torpor.Sessions.Tracking;

namespace Torpor.Sessions.Writes;

/// <summary>
/// The writes of one batch whose affected rows must be checked (ADR-0010, Decision 3), by their
/// position in the batch. A batch with no versioned write allocates nothing.
/// </summary>
internal struct StaleWriteChecks
{
    private List<(int Position, PendingWrite Write)>? _writes;

    /// <summary>Gets whether any write added to the batch must have its rows checked.</summary>
    public readonly bool HasAny => _writes is not null;

    /// <summary>Remembers a write added to the batch at a position, when its rows must be checked.</summary>
    /// <param name="position">The position of the write's command in the batch.</param>
    /// <param name="write">The write.</param>
    public void Note(int position, in PendingWrite write)
    {
        if (write.Tracker.ChecksRows(write.Kind))
        {
            (_writes ??= []).Add((position, write));
        }
    }

    /// <summary>Checks the rows each remembered command of an executed batch affected.</summary>
    /// <param name="batch">The batch, executed.</param>
    /// <exception cref="StaleObjectStateException">A versioned write affected no row.</exception>
    public readonly void Verify(DbBatch batch)
    {
        if (_writes is null)
        {
            return;
        }

        foreach (var (position, write) in _writes)
        {
            write.Tracker.VerifyAffected(write, batch.BatchCommands[position].RecordsAffected);
        }
    }
}
