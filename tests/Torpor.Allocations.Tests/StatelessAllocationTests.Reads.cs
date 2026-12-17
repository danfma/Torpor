using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Ordering.Domain.Orders;
using Ordering.Persistence.Orders;
using Torpor.Allocations.Tests.Reads;
using Torpor.Sessions;

namespace Torpor.Allocations.Tests;

public sealed partial class StatelessAllocationTests
{
    private const int ReadWarmups = 4;
    private const int ReadRepeats = 3;
    private const int ReadSmallRows = 100;
    private const int ReadLargeRows = 1_000;

    // A read-only tracked entry still allocates an EntityEntryTable slot across its parallel
    // arrays (nint entity ref + OrderId key + 3 byte-sized state/flag/due entries) and a
    // Dictionary<OrderId, int> entry (OrderId + hash/next/value/padding = 32 B); 59 B/row minimum.
    private static readonly int EntrySlotBytes =
        Unsafe.SizeOf<nint>() + Unsafe.SizeOf<OrderId>() + 3 + 32;

    // Measured over ReadWorld (scripted driver with tiered compilation off, Query<Order>().List()):
    // tracked ISession allocates 76,840 B for 100 orders and read-only ISession allocates 65,616 B;
    // a stateless session allocates no tracker, no entry table, no snapshot array, and no identity
    // map, so 100 rows cost 39,568 B (395.7 B/row), 1,000 rows cost 370,776 B (370.8 B/row), and a
    // second listing on the same stateless session costs 37,560 B. Identical on net10.0 and net11.0.
    // Because read-only ISession allocates extra per-row state beyond the 59 B/row lower bound in
    // EntrySlotBytes (~200 B/row of slack in the relative checks below), the exact byte pins here
    // are what catch a regression.
    private const long StatelessSmallListBytes = 39_568;
    private const long StatelessLargeListBytes = 370_776;
    private const long StatelessSecondListingBytes = 37_560;

    private const string WhenReadPinMoves =
        "The bytes of a stateless Query<Order>().List() moved: if the change is legitimate (a new "
        + "column on Order, say), update the pin; if per-row bytes grew with N or an entry/snapshot "
        + "is now allocated, ADR-0033's stateless read guarantee broke.";

    private static readonly ReadWorld ReadOrdersWorld = new();

    [Test]
    public async Task ListAllocatesNoEntryPerRow()
    {
        var tracked = SmallestRead(() => ListTrackedOrders(ReadSmallRows, readOnly: false));
        var readOnlySmall = SmallestRead(() => ListTrackedOrders(ReadSmallRows, readOnly: true));
        var readOnlyLarge = SmallestRead(() => ListTrackedOrders(ReadLargeRows, readOnly: true));
        var statelessSmall = SmallestRead(() => ListStatelessOrders(ReadSmallRows));
        var statelessLarge = SmallestRead(() => ListStatelessOrders(ReadLargeRows));
        var secondListing = SmallestRead(() => ListStatelessSecondListing(ReadSmallRows));
        var snapshots = ReadSmallRows * Unsafe.SizeOf<OrderSnapshot>();
        var entrySlots = ReadSmallRows * EntrySlotBytes;
        var rowDelta = (double)(ReadLargeRows - ReadSmallRows);
        var readOnlySlope = (readOnlyLarge - readOnlySmall) / rowDelta;
        var statelessSlope = (statelessLarge - statelessSmall) / rowDelta;

        await Assert
            .That(tracked - statelessSmall)
            .IsGreaterThanOrEqualTo(snapshots)
            .Because(
                $"a stateless list of {ReadSmallRows} orders allocated {statelessSmall} B against {tracked} B tracked"
            );

        await Assert
            .That(statelessSmall)
            .IsLessThanOrEqualTo(readOnlySmall - entrySlots)
            .Because(
                $"a stateless list of {ReadSmallRows} orders allocated {statelessSmall} B against {readOnlySmall} B read-only (expected at least {entrySlots} B saved without entry slots)"
            );

        await Assert
            .That(statelessSlope)
            .IsLessThanOrEqualTo(readOnlySlope - EntrySlotBytes)
            .Because(
                $"stateless growth was {statelessSlope:F1} B/row against {readOnlySlope:F1} B/row read-only (expected at least {EntrySlotBytes} B/row saved without entry slots): "
                    + WhenReadPinMoves
            );

        await Assert
            .That((double)statelessLarge / ReadLargeRows)
            .IsLessThanOrEqualTo((double)statelessSmall / ReadSmallRows)
            .Because(WhenReadPinMoves);

        await Assert
            .That(secondListing)
            .IsLessThanOrEqualTo(statelessSmall)
            .Because(WhenReadPinMoves);
        await Assert
            .That(statelessSmall)
            .IsEqualTo(StatelessSmallListBytes)
            .Because(WhenReadPinMoves);
        await Assert
            .That(statelessLarge)
            .IsEqualTo(StatelessLargeListBytes)
            .Because(WhenReadPinMoves);
        await Assert
            .That(secondListing)
            .IsEqualTo(StatelessSecondListingBytes)
            .Because(WhenReadPinMoves);
    }

    private static long ListTrackedOrders(int rows, bool readOnly)
    {
        using var session = ReadOrdersWorld.OpenSession(rows, 0);
        var query = readOnly ? session.Query<Order>().SetReadOnly(true) : session.Query<Order>();

        return ReadOrders(query.List, rows);
    }

    private static long ListStatelessOrders(int rows)
    {
        using var session = ReadOrdersWorld.OpenStatelessSession(rows, 0);
        var query = session.Query<Order>();

        return ReadOrders(query.List, rows);
    }

    private static long ListStatelessSecondListing(int rows)
    {
        using var session = ReadOrdersWorld.OpenStatelessSession(rows, 0);
        var query = session.Query<Order>();

        ReadOrders(query.List, rows);

        return ReadOrders(query.List, rows);
    }

    /// <summary>Measures one read and checks it read every row, so a read that read nothing measures nothing.</summary>
    private static long ReadOrders<TEntity>(Func<IList<TEntity>> read, int expected)
    {
        var (bytes, rows) = FlushMeter.Measure(read);

        if (rows.Count != expected)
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
