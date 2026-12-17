using System;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Ordering.Domain.Orders;
using Ordering.Persistence.Orders;
using Torpor.Sessions;
using Torpor.Tests.Sessions.Fakes;

namespace Torpor.Allocations.Tests;

/// <summary>
/// What the writes of a stateless session allocate (ADR-0033, Decisions 2 and 4), over the scripted
/// driver of note 0014 with tiered compilation off: a stateless session keeps no entry and no
/// snapshot, so an import costs the batch, its commands and its parameters and nothing that grows
/// with the rows, and a single write costs the same whether it is the second or the thousandth. The
/// bytes are the same on any machine, once warm-up runs have paid the one-time costs.
/// </summary>
/// <remarks>
/// What is exact: the bytes of every single insert after the first (one pinned number, equal for the
/// thousand). What is within a tolerance: Torpor's own bytes per order of <c>InsertMultiple</c>,
/// which is a slope, <c>(bytes of 100 orders - bytes of 10) / 90</c>, and is zero within
/// <see cref="OwnTolerance"/>; that is under the 8 bytes of one reference per order, so a copy of the
/// orders in an array that is not the pool's shows, and so does one of the versions of the call (in the
/// test of the generated versions). The comparison
/// with <c>Add</c> and <c>Flush</c> is a lower bound, the size of a snapshot. Stateless reads are
/// pinned beside them in <c>ListAllocatesNoEntryPerRow</c> (in
/// <c>StatelessAllocationTests.Reads.cs</c>), confirming that neither entry slots nor snapshots grow
/// with the rows read.
/// </remarks>
[NotInParallel]
public sealed partial class StatelessAllocationTests
{
    private const int Warmups = 4;
    private const int Repeats = 3;
    private const int Few = 10;
    private const int Many = 100;
    private const int Singles = 1_000;

    private const double OwnTolerance = 2;

    // Torpor's own bytes per order of InsertMultiple, the call minus the driver's batch commands: none.
    // A flush of the same orders (Add and Flush) allocates 20.7 B of its own and 528.2 B to track each.
    private const double InsertManyBytesPerOrder = 0;

    // The same call for entities whose version comes back with the write, over the scripted driver:
    // the call keeps the versions in an array rented from the pool until it accepts them, which costs
    // nothing a row, so the 40 B are the driver's (its result sets and the boxed versions it reads).
    // An array of the versions that is not the pool's would add 4 B a row, which the tolerance does
    // not hide.
    private const double InsertManyStampsBytesPerStamp = 40;

    // The bytes of one single Insert after the first, over the scripted driver (a real driver
    // allocates its own). What matters is that they are the same for every insert, whatever came before.
    private const long SingleInsertBytes = 112;

    private const string WhenItFailsForAGoodReason =
        "If the change is legitimate (a new column grows the statement, say), run the explicit test "
        + "WriteAllocationReport.PrintTheAttributionTable to see which phase moved, then update the "
        + "pinned number here. If the bytes now grow with the rows, or a single write allocates more "
        + "than the one before it, a stateless session started to keep something (ADR-0033, Decision 2).";

    private static readonly ScriptedDriver StampDriver = new()
    {
        SupportsBatches = true,
        RecordsEvents = false,
    };
    private static readonly SessionFactory Stamps = StampFactory(StampDriver);

    // One factory, as an application has one: its statement text and caches are paid once.
    private static readonly SessionFactory Factory = WriteShape.FactoryOver(
        new ScriptedDriver { SupportsBatches = true, RecordsEvents = false }
    );

    [Test]
    public async Task InsertMultipleAllocatesNoEntry()
    {
        ProveItSendsOneBatchOfEveryOrder(Many);

        var stateless = StatelessBytesPerOrder();
        var tracked = FlushMeter.PerEntity(WriteShape.Orders, modified: false);
        var snapshot = Unsafe.SizeOf<OrderSnapshot>();

        // The bytes of the call per order are the batch's: nothing of Torpor's own grows with the
        // rows, and neither the entry nor the snapshot of a tracked order is built.
        await Assert
            .That(stateless)
            .IsEqualTo(InsertManyBytesPerOrder)
            .Within(OwnTolerance)
            .Because(WhenItFailsForAGoodReason);

        await Assert
            .That(tracked.Tracking + tracked.Own - stateless)
            .IsGreaterThanOrEqualTo(snapshot)
            .Because(
                $"InsertMultiple allocated {stateless:F1} B per order against {tracked.Tracking:F1} B "
                    + $"to track it and {tracked.Own:F1} B to flush it with Add and Flush"
            );
    }

    [Test]
    public async Task SingleInsertIsFlat()
    {
        ProveItSendsEveryInsert(Singles);

        var bytes = SmallestPerInsert();

        // The first insert opens the connection of its session; every other one is the same bytes,
        // whatever came before it, so N single inserts are one insert N times.
        var rest = bytes.Skip(1).ToArray();

        await Assert
            .That(rest.Distinct().ToArray())
            .HasSingleItem()
            .Because(
                $"the single inserts after the first ranged from {rest.Min()} B to {rest.Max()} B"
            );
        await Assert.That(rest[0]).IsEqualTo(SingleInsertBytes).Because(WhenItFailsForAGoodReason);
    }

    [Test]
    public async Task InsertMultipleOfGeneratedVersionsAllocatesNoUnpooledArray()
    {
        ProveItSendsOneBatchOfEveryStamp(Many);

        var stateless = Slope(count => InsertManyStamps(count));

        // The versions of the call wait in a pooled array until the call accepts them: a call that held
        // them in an array it allocates would add its four bytes a row to the driver's.
        await Assert
            .That(stateless)
            .IsEqualTo(InsertManyStampsBytesPerStamp)
            .Within(OwnTolerance)
            .Because(WhenItFailsForAGoodReason);
    }

    /// <summary>
    /// Torpor's bytes per order in one <c>InsertMultiple</c>: the call minus what the scripted driver
    /// allocates for the same batch commands, as <see cref="FlushMeter"/> does for a flush.
    /// </summary>
    private static double StatelessBytesPerOrder() => Slope(InsertMany);

    private static double Slope(Func<int, long> bytesOf)
    {
        var few = Smallest(() => bytesOf(Few));
        var many = Smallest(() => bytesOf(Many));

        return (many - few) / (double)(Many - Few);
    }

    private static long InsertMany(int count)
    {
        var driver = FlushMeter.DriverBytes(count);
        var orders = WriteShape.CreateOrders(count);

        using var session = Factory.OpenStatelessSession();

        return FlushMeter.BytesAllocatedBy(() => session.InsertMultiple(orders)) - driver;
    }

    private static long InsertManyStamps(int count)
    {
        var driver = FlushMeter.DriverBytes(count);
        var stamps = NewStamps(count);

        StampDriver.Returned.Clear();
        StampDriver.Returned.AddRange(Enumerable.Repeat<uint?>(1u, count));

        using var session = Stamps.OpenStatelessSession();

        return FlushMeter.BytesAllocatedBy(() => session.InsertMultiple(stamps)) - driver;
    }

    private static void ProveItSendsOneBatchOfEveryStamp(int count)
    {
        var driver = new ScriptedDriver { SupportsBatches = true };
        var factory = StampFactory(driver);

        driver.Returned.AddRange(Enumerable.Repeat<uint?>(7u, count));

        using var session = factory.OpenStatelessSession();

        var stamps = NewStamps(count);

        session.InsertMultiple(stamps);

        if (
            !driver.BatchSizes.SequenceEqual([count]) || stamps.Any(stamp => stamp.RowVersion != 7u)
        )
        {
            throw new InvalidOperationException(
                $"Expected one batch of {count} stamps, each with the version it got back."
            );
        }
    }

    private static Stamp[] NewStamps(int count) =>
        [.. Enumerable.Range(0, count).Select(_ => new Stamp(Guid.NewGuid(), "probe"))];

    private static SessionFactory StampFactory(ScriptedDriver driver) =>
        WriteShape.FactoryOver(driver, static catalog =>
            catalog.Add<StampPersistence, Stamp, Guid, StampSnapshot>()
        );

    /// <summary>The bytes of each of a thousand single inserts in one session, the smallest of several runs.</summary>
    private static long[] SmallestPerInsert()
    {
        for (var warmup = 0; warmup < Warmups; warmup++)
        {
            InsertEach();
        }

        var smallest = InsertEach();

        for (var repeat = 1; repeat < Repeats; repeat++)
        {
            smallest = smallest.Zip(InsertEach(), Math.Min).ToArray();
        }

        return smallest;
    }

    private static long[] InsertEach()
    {
        var orders = WriteShape.CreateOrders(Singles);
        var bytes = new long[Singles];

        using var session = Factory.OpenStatelessSession();

        for (var index = 0; index < Singles; index++)
        {
            var order = orders[index];

            bytes[index] = FlushMeter.BytesAllocatedBy(() => session.Insert(order));
        }

        return bytes;
    }

    /// <summary>A measurement of a call that sent nothing would measure nothing: check, on a driver of its own.</summary>
    private static void ProveItSendsOneBatchOfEveryOrder(int count)
    {
        var driver = new ScriptedDriver { SupportsBatches = true };
        var factory = WriteShape.FactoryOver(driver);

        using var session = factory.OpenStatelessSession();

        session.InsertMultiple(WriteShape.CreateOrders(count));

        if (!driver.BatchSizes.SequenceEqual([count]))
        {
            throw new InvalidOperationException(
                $"Expected one batch of {count} orders, saw [{string.Join(", ", driver.BatchSizes)}]."
            );
        }
    }

    private static void ProveItSendsEveryInsert(int count)
    {
        var driver = new ScriptedDriver { SupportsBatches = true };
        var factory = WriteShape.FactoryOver(driver);

        using var session = factory.OpenStatelessSession();

        foreach (var order in WriteShape.CreateOrders(count))
        {
            session.Insert(order);
        }

        if (driver.NonQueryCalls != count)
        {
            throw new InvalidOperationException(
                $"Expected {count} statements, the driver executed {driver.NonQueryCalls}."
            );
        }
    }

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
}
