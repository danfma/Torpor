using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Ordering.Domain.Orders;
using Ordering.Persistence.Orders;
using Torpor.Allocations.Tests.Reads;
using Torpor.Sessions;

namespace Torpor.Allocations.Tests;

// Partial companion to StatelessAllocationTests (PR #136) for read-path allocation pins; kept in
// its own partial file and without repeating the class-level [NotInParallel] so merges stay clean.
public sealed partial class StatelessAllocationTests
{
    private const int ReadWarmups = 4;
    private const int ReadRepeats = 3;
    private const int ReadSmallRows = 100;
    private const int ReadLargeRows = 1_000;

    // Measured over ReadWorld (scripted driver with tiered compilation off, Query<Order>().List()):
    // tracked ISession allocates 76,840 B for 100 orders and read-only ISession allocates 65,616 B;
    // a stateless session allocates no tracker, no entry table, no snapshot array, and no identity
    // map, so 100 rows cost 39,568 B (395.7 B/row), 1,000 rows cost 370,776 B (370.8 B/row), and a
    // second list on the same stateless session costs 37,560 B. Identical on net10.0 and net11.0.
    private const long StatelessSmallListBytes = 39_568;
    private const long StatelessLargeListBytes = 370_776;
    private const long StatelessSecondPageBytes = 37_560;

    private const string WhenReadPinMoves =
        "The bytes of a stateless Query<Order>().List() moved: if the change is legitimate (a new "
        + "column on Order, say), update the pin; if per-row bytes grew with N or an entry/snapshot "
        + "is now allocated, ADR-0033's stateless read guarantee broke.";

    private static readonly ReadWorld ReadOrdersWorld = new();

    [Test]
    [NotInParallel]
    public async Task ListAllocatesNoEntryPerRow()
    {
        var tracked = SmallestRead(() => ListTrackedOrders(ReadSmallRows, readOnly: false));
        var readOnly = SmallestRead(() => ListTrackedOrders(ReadSmallRows, readOnly: true));
        var statelessSmall = SmallestRead(() => ListStatelessOrders(ReadSmallRows));
        var statelessLarge = SmallestRead(() => ListStatelessOrders(ReadLargeRows));
        var secondPage = SmallestRead(() => ListStatelessSecondPage(ReadSmallRows));
        var snapshots = ReadSmallRows * Unsafe.SizeOf<OrderSnapshot>();

        await Assert
            .That(tracked - statelessSmall)
            .IsGreaterThanOrEqualTo(snapshots)
            .Because(
                $"a stateless list of {ReadSmallRows} orders allocated {statelessSmall} B against {tracked} B tracked"
            );

        await Assert
            .That(statelessSmall)
            .IsLessThan(readOnly)
            .Because(
                $"a stateless list of {ReadSmallRows} orders allocated {statelessSmall} B against {readOnly} B read-only"
            );

        await Assert
            .That((double)statelessLarge / ReadLargeRows)
            .IsLessThanOrEqualTo((double)statelessSmall / ReadSmallRows)
            .Because(WhenReadPinMoves);

        await Assert.That(secondPage).IsLessThanOrEqualTo(statelessSmall).Because(WhenReadPinMoves);
        await Assert
            .That(statelessSmall)
            .IsEqualTo(StatelessSmallListBytes)
            .Because(WhenReadPinMoves);
        await Assert
            .That(statelessLarge)
            .IsEqualTo(StatelessLargeListBytes)
            .Because(WhenReadPinMoves);
        await Assert.That(secondPage).IsEqualTo(StatelessSecondPageBytes).Because(WhenReadPinMoves);
    }

    private static long ListTrackedOrders(int rows, bool readOnly)
    {
        using var session = ReadOrdersWorld.OpenSession(rows, 0);
        var query = session.Query<Order>();

        if (readOnly)
        {
            query = query.SetReadOnly(true);
        }

        return ReadOrders(query.List, rows);
    }

    private static long ListStatelessOrders(int rows)
    {
        using var session = ReadOrdersWorld.OpenStatelessSession(rows, 0);
        var query = session.Query<Order>();

        return ReadOrders(query.List, rows);
    }

    private static long ListStatelessSecondPage(int rows)
    {
        using var session = ReadOrdersWorld.OpenStatelessSession(rows, 0);
        var query = session.Query<Order>();

        ReadOrders(query.List, rows);

        return ReadOrders(query.List, rows);
    }

    /// <summary>Measures one read and checks it read every row, so a read that read nothing measures nothing.</summary>
    private static long ReadOrders<TEntity>(Func<IList<TEntity>> read, int expected)
    {
        IList<TEntity>? rows = null;
        var bytes = FlushMeter.BytesAllocatedBy(() => rows = read());

        if (rows!.Count != expected)
        {
            throw new InvalidOperationException($"Expected {expected} rows, read {rows.Count}.");
        }

        return bytes;
    }

    private static long SmallestRead(Func<long> run)
    {
        for (var warmup = 0; warmup < ReadWarmups; warmup++)
        {
            run();
        }

        var smallest = run();

        for (var repeat = 1; repeat < ReadRepeats; repeat++)
        {
            smallest = Math.Min(smallest, run());
        }

        return smallest;
    }
}
