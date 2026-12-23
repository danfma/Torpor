using System;
using System.Threading.Tasks;
using Ordering.Domain.Orders;
using Ordering.Persistence;
using Torpor.Sessions;
using Torpor.Sql.Dialects;
using Torpor.Sql.Providers;
using Torpor.Tests.Sessions.Fakes;
using Torpor.Tests.Sql.Providers;

namespace Torpor.Allocations.Tests;

/// <summary>
/// ADR-0041, Decision 9: what an entity query allocates, from the criteria to its empty list, over
/// the scripted driver. The pins of the projected queries include the session, so a field added to
/// every criteria stays under their tolerance.
/// </summary>
[NotInParallel]
public sealed class EntityQueryAllocationTests
{
    private const int Warmups = 4;
    private const int Repeats = 3;

    // Measured equal on .NET 10 and 11.
    private const long Stateless = 2_360L;
    private const long Tracked = 2_408L;

    private static long _sink;

    [Test]
    public async Task AStatelessEntityQueryAllocatesExactlyThis()
    {
        using var session = Factory().OpenStatelessSession();

        var bytes = Smallest(() => _sink += session.Query<Order>().List().Count);

        await Assert.That(bytes).IsEqualTo(Stateless);
    }

    [Test]
    public async Task ATrackedEntityQueryAllocatesExactlyThis()
    {
        using var session = Factory().OpenSession();

        var bytes = Smallest(() => _sink += session.Query<Order>().List().Count);

        await Assert.That(bytes).IsEqualTo(Tracked);
    }

    /// <summary>The driver keeps no log, whose growth would be counted as the query's.</summary>
    private static SessionFactory Factory() =>
        SessionFactory.Create(
            new DatabaseProvider(
                PostgreSqlDialect.Instance,
                new NoopBinder(),
                new ScriptedDataSource(new ScriptedDriver { RecordsEvents = false })
            ),
            OrderingMappings.AddTo
        );

    private static long Smallest(Action step)
    {
        for (var warmup = 0; warmup < Warmups; warmup++)
        {
            FlushMeter.BytesAllocatedBy(step);
        }

        var smallest = FlushMeter.BytesAllocatedBy(step);

        for (var repeat = 1; repeat < Repeats; repeat++)
        {
            smallest = Math.Min(smallest, FlushMeter.BytesAllocatedBy(step));
        }

        return smallest;
    }
}
