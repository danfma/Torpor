using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Ordering.Domain.Orders;
using Ordering.Persistence;
using Ordering.Persistence.Orders;
using Torpor.Sessions;
using Torpor.Sessions.Queries.Criteria;
using Torpor.Sql.Dialects;
using Torpor.Sql.Providers;
using Torpor.Tests.Sessions.Fakes;
using Torpor.Tests.Sql.Providers;

namespace Torpor.Allocations.Tests;

/// <summary>
/// ADR-0023: a <c>[Query]</c> method of the sample costs no more than the criteria written by hand.
/// </summary>
[NotInParallel]
public sealed class TextQueryAllocationTests
{
    [Test]
    public async Task AGeneratedQueryAllocatesNoMoreThanTheCriteriaWrittenByHand()
    {
        var ids = new[]
        {
            OrderId.From(Guid.Parse("a0000000-0000-0000-0000-000000000001")),
            OrderId.From(Guid.Parse("a0000000-0000-0000-0000-000000000002")),
        };

        var generated = Bytes(context => context.Orders.InStatus(ids, OrderStatus.Draft));

        var written = Bytes(context =>
            context
                .Session.Query<Order>()
                .Where(
                    Restrictions.And(
                        OrderColumns.Id.In(ids),
                        OrderColumns.Status.Eq(OrderStatus.Draft)
                    )
                )
                .OrderBy(OrderColumns.Number)
                .OrderBy(OrderColumns.Id.Desc())
                .ListAsync()
        );

        await Assert.That(generated).IsLessThanOrEqualTo(written);
    }

    /// <summary>The driver keeps no log, whose growth would be counted as the query's.</summary>
    private static long Bytes(Func<OrderingSession, ValueTask<IList<Order>>> call)
    {
        var driver = new ScriptedDriver { RecordsEvents = false, AnswersAtOnce = true };

        var factory = SessionFactory.Create(
            new DatabaseProvider(
                PostgreSqlDialect.Instance,
                new NoopBinder(),
                new ScriptedDataSource(driver)
            ),
            OrderingMappings.AddTo
        );

        using var session = factory.OpenSession();
        var context = new OrderingSession(session);

        return FlushMeter.SmallestBytesAllocatedByACompletedCall(() => call(context));
    }
}
