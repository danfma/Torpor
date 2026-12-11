using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Ordering.Domain.Orders;
using Ordering.Persistence.Orders;
using Torpor.Allocations.Tests.Reads;
using Torpor.Sessions;

namespace Torpor.Allocations.Tests;

/// <summary>
/// What a read-only read saves (ADR-0032, Decision 10), over the scripted database of note 0015:
/// a read-only entry keeps no snapshot, so a type whose entries are all read-only never allocates
/// its snapshot array, never captures and never serializes a <c>jsonb</c> document, and a flush
/// after it compares nothing. Each read runs in a fresh session; the bytes are the smallest of
/// several runs after warm-up runs, exact and pinned on each target framework; only the call that
/// reads is measured, the criteria and its mode are built before it. The unit twin of the
/// flush test, which shows <c>Changes</c> is never called, is
/// <c>ReadOnlyQueriesTests.AReadOnlyCriteriaInAWritableSessionReadsItsRowsAndFetchesReadOnlyAndWritesNoChange</c>
/// in <c>Torpor.Tests</c>, over a counting persistence.
/// </summary>
[NotInParallel]
public sealed class ReadOnlyAllocationTests
{
    private const int Warmups = 4;
    private const int Repeats = 3;

    private const int Rows = ReadMeter.ManyOwners;
    private const int FetchedOwners = ReadMeter.FewOwners;
    private const int LinesPerOwner = ReadMeter.ManyChildren;

    private const string WhenAPinMoves =
        "The bytes of a read-only read moved: if the change is legitimate (a new column, say), "
        + "update the pin; if it is a snapshot or a capture of a read-only entry, ADR-0032's "
        + "saving (Decision 10) broke.";

    // Measured on this branch over the scripted driver. A tracked list of the same 100 orders
    // allocates 84,152 B: the read-only one saves exactly the snapshot array (100 slots of 112 B and
    // its 24 B header). The fetch saves about 49 B per line against 399.2 B tracked, and the jsonb read
    // 128 B per row (the document's 104 B text and its 24 B slot) against 57,352 B tracked.
    private const long ReadOnlyListBytes = 72_928;
#if NET11_0_OR_GREATER
    // The runtime's own growth of a list differs by 8 bytes on net11.0 (measured; not Torpor).
    private const long ReadOnlyFetchBytes = 350_048;
#else
    private const long ReadOnlyFetchBytes = 350_056;
#endif
    private const long ReadOnlyJsonbBytes = 44_528;

    // The snapshot array of the 100 listed orders: 100 slots of 112 B and its 24 B header.
    private const long FirstPromotionBytes = 11_224;

    private static readonly ReadWorld Orders = new();
    private static readonly MemoWorld Memos = new();

    [Test]
    public async Task ReadOnlyListSavesTheSnapshotOfEachRow()
    {
        var tracked = Smallest(() => ListOrders(readOnly: false));
        var readOnly = Smallest(() => ListOrders(readOnly: true));
        var snapshots = Rows * Unsafe.SizeOf<OrderSnapshot>();

        await Assert
            .That(tracked - readOnly)
            .IsGreaterThanOrEqualTo(snapshots)
            .Because(
                $"a read-only list of {Rows} orders allocated {readOnly} B against {tracked} B tracked"
            );
        await Assert.That(readOnly).IsEqualTo(ReadOnlyListBytes).Because(WhenAPinMoves);
    }

    [Test]
    public async Task ReadOnlyFetchSavesTheSnapshotOfEachChild()
    {
        var tracked = Smallest(() => FetchOrders(readOnly: false));
        var readOnly = Smallest(() => FetchOrders(readOnly: true));
        var lines = FetchedOwners * LinesPerOwner;
        var snapshots =
            (FetchedOwners * Unsafe.SizeOf<OrderSnapshot>())
            + (lines * Unsafe.SizeOf<OrderLineSnapshot>());

        await Assert
            .That(tracked - readOnly)
            .IsGreaterThanOrEqualTo(snapshots)
            .Because(
                $"a read-only fetch of {FetchedOwners} orders and {lines} lines allocated "
                    + $"{(double)readOnly / lines:F1} B per line against {(double)tracked / lines:F1} B tracked"
            );
        await Assert.That(readOnly).IsEqualTo(ReadOnlyFetchBytes).Because(WhenAPinMoves);
    }

    [Test]
    public async Task ReadOnlyJsonbReadSerializesNothing()
    {
        var tracked = Smallest(() => ListMemos(readOnly: false));
        var readOnly = Smallest(() => ListMemos(readOnly: true));

        // A tracked read serializes each document into a new string of the snapshot, besides the
        // snapshot slot itself; a read-only read does neither.
        var texts = Rows * StringBytes(MemoRowSet.Document.Length);

        await Assert
            .That(tracked - readOnly)
            .IsGreaterThanOrEqualTo(texts + (Rows * Unsafe.SizeOf<MemoSnapshot>()))
            .Because(
                $"a read-only read of {Rows} memos allocated {readOnly} B against {tracked} B tracked"
            );
        await Assert.That(readOnly).IsEqualTo(ReadOnlyJsonbBytes).Because(WhenAPinMoves);
    }

    [Test]
    public async Task FlushAfterReadOnlyListAllocatesNothing()
    {
        var flush = Smallest(() =>
        {
            using var session = Orders.OpenSession(Rows, 0);

            Listing(session).SetReadOnly(true).List();

            return FlushMeter.BytesAllocatedBy(session.Flush);
        });

        await Assert.That(flush).IsEqualTo(0);
    }

    [Test]
    public async Task PromotionCapturesOnce()
    {
        var keys = ReadWorld.KeysOf(Rows);
        var bytes = SmallestPair(() =>
        {
            using var session = Orders.OpenSession(Rows, 0);

            Listing(session).SetReadOnly(true).List();

            var first = FlushMeter.BytesAllocatedBy(() => session.Get<Order, OrderId>(keys[0]));
            var others = FlushMeter.BytesAllocatedBy(() =>
            {
                for (var index = 1; index < keys.Length; index++)
                {
                    session.Get<Order, OrderId>(keys[index]);
                }
            });

            Verify(session, keys);

            return (first, others);
        });

        // The first promotion allocates the snapshot array, for every slot of the table at once;
        // the others capture into it and allocate nothing.
        await Assert
            .That(bytes.First)
            .IsGreaterThanOrEqualTo(Rows * Unsafe.SizeOf<OrderSnapshot>());
        await Assert.That(bytes.First).IsEqualTo(FirstPromotionBytes).Because(WhenAPinMoves);
        await Assert.That(bytes.Others).IsEqualTo(0);
    }

    private static long ListOrders(bool readOnly)
    {
        using var session = Orders.OpenSession(Rows, 0);
        var criteria = readOnly ? Listing(session).SetReadOnly(true) : Listing(session);

        return Read(criteria.List, Rows);
    }

    private static long FetchOrders(bool readOnly)
    {
        using var session = Orders.OpenSession(FetchedOwners, LinesPerOwner);
        var criteria = session
            .Query<Order>()
            .Where(OrderColumns.Id.In(ReadWorld.KeysOf(FetchedOwners)))
            .OrderBy(OrderColumns.Id)
            .Fetch(OrderAssociations.Lines);

        return Read((readOnly ? criteria.SetReadOnly(true) : criteria).List, FetchedOwners);
    }

    private static long ListMemos(bool readOnly)
    {
        using var session = Memos.OpenSession(Rows);
        var criteria = readOnly ? session.Query<Memo>().SetReadOnly(true) : session.Query<Memo>();

        return Read(criteria.List, Rows);
    }

    private static Sessions.Queries.Criteria.ICriteria<Order> Listing(ISession session) =>
        session
            .Query<Order>()
            .Where(OrderColumns.Id.In(ReadWorld.KeysOf(Rows)))
            .OrderBy(OrderColumns.Id);

    /// <summary>Measures one read and checks it read every row, so a read that read nothing measures nothing.</summary>
    private static long Read<TEntity>(Func<IList<TEntity>> read, int expected)
    {
        IList<TEntity>? rows = null;
        var bytes = FlushMeter.BytesAllocatedBy(() => rows = read());

        if (rows!.Count != expected)
        {
            throw new InvalidOperationException($"Expected {expected} rows, read {rows.Count}.");
        }

        return bytes;
    }

    private static void Verify(ISession session, OrderId[] keys)
    {
        for (var index = 0; index < keys.Length; index++)
        {
            if (session.IsReadOnly(session.Get<Order, OrderId>(keys[index])!))
            {
                throw new InvalidOperationException($"Order {index} was not promoted.");
            }
        }
    }

    /// <summary>The bytes of a string of <paramref name="length"/> characters on a 64-bit runtime.</summary>
    private static int StringBytes(int length) => (22 + (2 * length) + 7) & ~7;

    private static long Smallest(Func<long> run)
    {
        for (var warmup = 0; warmup < Warmups; warmup++)
        {
            run();
        }

        var smallest = run();

        for (var repeat = 1; repeat < Repeats; repeat++)
        {
            smallest = Math.Min(smallest, run());
        }

        return smallest;
    }

    private static (long First, long Others) SmallestPair(Func<(long First, long Others)> run)
    {
        for (var warmup = 0; warmup < Warmups; warmup++)
        {
            run();
        }

        var smallest = run();

        for (var repeat = 1; repeat < Repeats; repeat++)
        {
            var next = run();

            smallest = (
                Math.Min(smallest.First, next.First),
                Math.Min(smallest.Others, next.Others)
            );
        }

        return smallest;
    }
}
