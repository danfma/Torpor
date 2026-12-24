using System;
using System.Buffers;
using System.Collections.Generic;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Diagnostics;
using Torpor.Sessions.Writes;

namespace Torpor.Sessions.Joins.Coalescing;

/// <summary>
/// The delete of many links of one join table. The statement returns the position of each link it
/// removed, so the first link already gone, in write order, is named as a single delete names it.
/// </summary>
internal sealed class JoinArrayDelete(
    List<JoinWrite> writes,
    int[] members,
    JoinStatements statements
) : JoinArrayCommand(writes, members, statements)
{
    // How many rows the statement removed for each link, counted up to two.
    private byte[]? _removed;

    // The statement returns rows, so a flush with one must read its results.
    public override bool ReturnsVersion(WriteKind kind) => true;

    public override ReturnedRow ReadReturned(in PendingWrite write, DbDataReader reader)
    {
        var removed = Clean();

        while (reader.Read())
        {
            Tally(removed, reader.GetInt64(0));
        }

        return new ReturnedRow(Returned: true, Version: 0);
    }

    public override async ValueTask<ReturnedRow> ReadReturnedAsync(
        PendingWrite write,
        DbDataReader reader,
        CancellationToken cancellationToken
    )
    {
        var removed = Clean();

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            Tally(removed, reader.GetInt64(0));
        }

        return new ReturnedRow(Returned: true, Version: 0);
    }

    public override void VerifyAffected(in PendingWrite write, int affected)
    {
        var removed = _removed
            ?? throw new InvalidOperationException(
                "The delete of several links returned no result."
            );

        for (var row = 0; row < Count; row++)
        {
            if (removed[row] == 1)
            {
                continue;
            }

            var owner = OwnerAt(row);

            if (removed[row] == 0)
            {
                var id = owner.Host.OwnerKey.Identify(owner.Host.EntityAt(owner.EntryIndex));

                throw TorporTelemetry.Raised(
                    new StaleObjectStateException(owner.OwnerType, id),
                    owner.OwnerType
                );
            }

            throw new InvalidOperationException(
                $"The delete of a link of '{owner.OwnerType.FullName}' removed more than 1 row."
            );
        }
    }

    public override void Release()
    {
        base.Release();

        if (_removed is { } removed)
        {
            _removed = null;
            ArrayPool<byte>.Shared.Return(removed);
        }
    }

    private protected override string TextFor(WriteKind kind) => Sql.Delete;

    private byte[] Clean()
    {
        _removed ??= ArrayPool<byte>.Shared.Rent(Count);
        _removed.AsSpan(0, Count).Clear();

        return _removed;
    }

    private void Tally(byte[] removed, long position)
    {
        if (position < 1 || position > Count)
        {
            throw new InvalidOperationException(
                $"The delete of several links returned position {position}, outside 1 to {Count}."
            );
        }

        if (removed[position - 1] < 2)
        {
            removed[position - 1]++;
        }
    }
}
