using System;
using System.Collections.Generic;

namespace Torpor.Allocations.Tests.Reads;

/// <summary>
/// The control of the read probes: what code that reads the same rows by hand allocates, with no
/// ORM: one record per row, grouped by the owner key in a dictionary, as the benchmarks'
/// hand-written <c>fk = ANY($1)</c> contender does. It reads the same scripted rows, so the
/// driver's strings are in it as they are in Torpor's numbers.
/// </summary>
internal static class HandWrittenRead
{
    /// <summary>Reads the owners and then the children of all of them, and groups the children.</summary>
    /// <param name="owners">The orders.</param>
    /// <param name="children">The lines of each order.</param>
    /// <returns>The bytes allocated, the smallest of several runs after warm-up.</returns>
    public static long Measure(int owners, int children)
    {
        for (var warmup = 0; warmup < 4; warmup++)
        {
            Once(owners, children);
        }

        var smallest = Once(owners, children);

        for (var repeat = 1; repeat < 3; repeat++)
        {
            smallest = Math.Min(smallest, Once(owners, children));
        }

        return smallest;
    }

    private static long Once(int owners, int children)
    {
        var keys = new Guid[owners];

        for (var index = 0; index < owners; index++)
        {
            keys[index] = Owners.IdOf(index);
        }

        var parents = new RowSetReader(new OrderRowSet(owners));
        var lines = new RowSetReader(new OrderLineRowSet(keys, children));

        return FlushMeter.BytesAllocatedBy(() => ReadAll(parents, lines));
    }

    private static int ReadAll(RowSetReader parents, RowSetReader lines)
    {
        var orders = new List<OrderRecord>();

        while (parents.Read())
        {
            orders.Add(
                new OrderRecord(
                    parents.GetGuid(0),
                    parents.GetString(1),
                    parents.GetString(2),
                    parents.IsDBNull(3) ? null : parents.GetString(3),
                    parents.GetInt32(5),
                    parents.GetDecimal(6),
                    parents.GetString(7),
                    parents.GetGuid(8)
                )
            );
        }

        var groups = new Dictionary<Guid, List<LineRecord>>();

        while (lines.Read())
        {
            var owner = lines.GetGuid(3);

            if (!groups.TryGetValue(owner, out var group))
            {
                group = [];
                groups.Add(owner, group);
            }

            group.Add(
                new LineRecord(lines.GetGuid(0), lines.GetString(1), lines.GetInt32(2), owner)
            );
        }

        return orders.Count + groups.Count;
    }

    private sealed record OrderRecord(
        Guid Id,
        string Number,
        string Status,
        string? Notes,
        int Version,
        decimal Amount,
        string Currency,
        Guid Customer
    );

    private sealed record LineRecord(Guid Id, string Description, int Quantity, Guid Order);
}
