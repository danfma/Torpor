using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Ordering.Domain.Orders;
using Torpor.Samples.Tests.Orders;
using Torpor.Samples.Tests.Sessions.Fakes;
using Torpor.Sessions;
using Torpor.Testing.Sessions;

namespace Torpor.Samples.Tests.Sessions;

/// <summary>
/// The owner guard (ADR-0024) of an owner made read-only during the flush that made it due (ADR-0032,
/// Decision 5): code the flush calls, here the binding of an update, can reach the session. An owner whose guard
/// is only due is made read-only and its guard dropped, so the flush sends no version-only update of
/// a read-only entity; one whose guard the flush is writing is refused.
/// </summary>
public sealed class ReadOnlyGuardTests
{
    private const string GuardOrder =
        "UPDATE \"orders\" SET \"version\" = $1 WHERE \"id\" = $2 AND \"version\" = $3";

    private static readonly Guid FirstId = Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964ff");
    private static readonly Guid SecondId = Guid.Parse("7f9619ff-8b86-d011-b42d-00c04fc964ff");

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnOwnerMadeReadOnlyWhileItsGuardIsDueIsGivenNoVersionOnlyUpdate(
        SessionApi api
    )
    {
        var scenario = new SessionScenario(SessionDeleteReentrancyTests.RegisterHookedOrders);
        await using var session = scenario.Factory.OpenSession();
        var (first, second) = await TwoOrdersWithANewLineEach(session, scenario, api);
        var refusals = new List<Exception>();

        // The first guard binds its update while the second is still only due.
        HookedOrderPersistence.DuringBindUpdate = Once(() =>
            Refused(refusals, () => session.SetReadOnly(second, true))
        );

        await session.Flush(api);

        HookedOrderPersistence.DuringBindUpdate = null;

        await Assert.That(refusals).IsEmpty();
        await Assert.That(session.IsReadOnly(second)).IsTrue();
        await Assert.That(Writes(scenario, GuardOrder)).Count().IsEqualTo(1);
        await Assert.That(first.Version).IsEqualTo(4);
        await Assert.That(second.Version).IsEqualTo(3);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnOwnerWhoseGuardTheFlushIsWritingCannotBeMadeReadOnly(SessionApi api)
    {
        var scenario = new SessionScenario(SessionDeleteReentrancyTests.RegisterHookedOrders);
        await using var session = scenario.Factory.OpenSession();
        var (first, _) = await TwoOrdersWithANewLineEach(session, scenario, api);
        var refusals = new List<Exception>();

        HookedOrderPersistence.DuringBindUpdate = Once(() =>
            Refused(refusals, () => session.SetReadOnly(first, true))
        );

        await session.Flush(api);

        HookedOrderPersistence.DuringBindUpdate = null;

        await Assert.That(refusals).Count().IsEqualTo(1);
        await Assert.That(refusals[0]).IsTypeOf<InvalidOperationException>();
        await Assert.That(refusals[0].Message).Contains("being written");
        await Assert.That(session.IsReadOnly(first)).IsFalse();
        await Assert.That(Writes(scenario, GuardOrder)).Count().IsEqualTo(2);
        await Assert.That(first.Version).IsEqualTo(4);
    }

    /// <summary>Loads two orders at version 3 and queues a new line on each, so the flush guards both.</summary>
    private static async Task<(Order First, Order Second)> TwoOrdersWithANewLineEach(
        ISession session,
        SessionScenario scenario,
        SessionApi api
    )
    {
        scenario.Database.ReturnsRow(OrderRows.Columns(FirstId, "draft", "fragile", null));
        scenario.Database.ReturnsRow(OrderRows.Columns(SecondId, "draft", "fragile", null));

        var first = (await session.Get<Order, OrderId>(api, OrderId.From(FirstId)))!;
        var second = (await session.Get<Order, OrderId>(api, OrderId.From(SecondId)))!;

        first.AddLine(new OrderLine(Guid.NewGuid(), "pen", 2));
        second.AddLine(new OrderLine(Guid.NewGuid(), "ink", 1));

        return (first, second);
    }

    private static Action Once(Action action)
    {
        var done = false;

        return () =>
        {
            if (!done)
            {
                done = true;
                action();
            }
        };
    }

    private static List<ExecutedCommand> Writes(SessionScenario scenario, string sql) =>
        [.. scenario.Database.Persisted.Where(command => command.Sql == sql)];

    private static void Refused(List<Exception> refusals, Action call)
    {
        try
        {
            call();
        }
        catch (Exception refusal)
        {
            refusals.Add(refusal);
        }
    }
}
