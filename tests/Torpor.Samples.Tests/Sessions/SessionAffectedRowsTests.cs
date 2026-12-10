using System;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Samples.Tests.Orders;
using Torpor.Samples.Tests.Pages;
using Torpor.Sessions;
using Torpor.Sql.Providers;
using Torpor.Testing.Sessions;

namespace Torpor.Samples.Tests.Sessions;

/// <summary>
/// ADR-0019, Decision 6: every update and delete a flush sends checks its affected rows, whatever the
/// entity. A page has neither a version nor a tenant, so these are the writes that used to pass
/// silently when they affected no row.
/// </summary>
public sealed class SessionAffectedRowsTests
{
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnUnversionedUpdateThatAffectsNoRowThrowsAndNamesTheEntity(SessionApi api)
    {
        var scenario = ScenarioWithPages();

        scenario.Database.ReturnsRow(PageRow("home", "Home"));

        await using var session = scenario.Factory.OpenSession();
        var page = await session.Get<Page, string>(api, "home");

        page!.Retitle("Start");
        scenario.Database.AffectsRows(0);

        var stale = await Assert
            .That(async () => await session.Flush(api))
            .Throws<StaleObjectStateException>();

        await Assert.That(stale!.EntityType).IsEqualTo(typeof(Page));
        await Assert.That(stale.Identifier).IsEqualTo("home");
        await Assert.That(stale.Message).Contains("row-level security");
        await Assert.That(stale.Message).Contains("the write affected no row");
        await Assert.That(scenario.Database.Commands[1].Sql).StartsWith("UPDATE \"pages\"");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnUnversionedDeleteThatAffectsNoRowThrowsAndNamesTheEntity(SessionApi api)
    {
        var scenario = ScenarioWithPages();

        scenario.Database.ReturnsRow(PageRow("home", "Home"));

        await using var session = scenario.Factory.OpenSession();
        var page = await session.Get<Page, string>(api, "home");

        session.Delete(page!);
        scenario.Database.AffectsRows(0);

        var stale = await Assert
            .That(async () => await session.Flush(api))
            .Throws<StaleObjectStateException>();

        await Assert.That(stale!.EntityType).IsEqualTo(typeof(Page));
        await Assert.That(stale.Identifier).IsEqualTo("home");

        await Assert
            .That(scenario.Database.Commands[1].Sql)
            .IsEqualTo("DELETE FROM \"pages\" WHERE \"slug\" = $1");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnUnversionedStaleWriteInAnExplicitTransactionMakesItRollbackOnly(
        SessionApi api
    )
    {
        var scenario = ScenarioWithPages();

        scenario.Database.ReturnsRow(PageRow("home", "Home"));

        await using var session = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);
        var page = await session.Get<Page, string>(api, "home");

        page!.Retitle("Start");
        scenario.Database.AffectsRows(0);

        await Assert.That(async () => await session.Flush(api)).Throws<StaleObjectStateException>();

        await Assert
            .That(async () => await transaction.Commit(api))
            .Throws<InvalidOperationException>();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnUnversionedStaleWriteInASuppliedTransactionDiscardsTheSession(
        SessionApi api
    )
    {
        var scenario = ScenarioWithPages();
        var (connection, transaction) = SuppliedSessionOpeningTests.Application(scenario.Database);

        scenario.Database.ReturnsRow(PageRow("home", "Home"));

        await using var session = scenario
            .Factory.WithOptions()
            .Connection(connection)
            .Transaction(transaction)
            .OpenSession();

        var page = await session.Get<Page, string>(api, "home");

        page!.Retitle("Start");
        scenario.Database.AffectsRows(0);

        await Assert.That(async () => await session.Flush(api)).Throws<StaleObjectStateException>();

        await Assert
            .That(async () => await session.Get<Page, string>(api, "home"))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("must be discarded");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task TwoUnversionedUpdatesOnAnAtomicProviderRunInTheImplicitTransaction(
        SessionApi api
    )
    {
        var scenario = ScenarioWithPages(WriteBatching.Atomic);

        scenario.Database.ReturnsRow(PageRow("home", "Home"));
        scenario.Database.ReturnsRow(PageRow("about", "About"));

        await using var session = scenario.Factory.OpenSession();
        var home = await session.Get<Page, string>(api, "home");
        var about = await session.Get<Page, string>(api, "about");

        home!.Retitle("Start");
        about!.Retitle("Us");
        await session.Flush(api);

        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin,commit");
        await Assert.That(scenario.Database.Batches).IsEqualTo(1);

        await Assert
            .That(
                scenario.Database.Commands.Count(command =>
                    command.Sql.StartsWith("UPDATE", StringComparison.Ordinal)
                )
            )
            .IsEqualTo(2);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AStaleSecondUnversionedUpdateRollsTheFirstBackAndNamesItsEntity(
        SessionApi api
    )
    {
        var scenario = ScenarioWithPages(WriteBatching.Atomic);

        scenario.Database.ReturnsRow(PageRow("home", "Home"));
        scenario.Database.ReturnsRow(PageRow("about", "About"));

        await using var session = scenario.Factory.OpenSession();
        var home = await session.Get<Page, string>(api, "home");
        var about = await session.Get<Page, string>(api, "about");

        home!.Retitle("Start");
        about!.Retitle("Us");
        scenario.Database.AffectsRows(1, 0);

        var stale = await Assert
            .That(async () => await session.Flush(api))
            .Throws<StaleObjectStateException>();

        await Assert.That(stale!.Identifier).IsEqualTo("about");
        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin,rollback");

        await Assert
            .That(
                scenario.Database.Persisted.Where(command =>
                    command.Sql.StartsWith("UPDATE", StringComparison.Ordinal)
                )
            )
            .IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnInsertOnlyFlushStaysOneAtomicBatchWithNoTransaction(SessionApi api)
    {
        var scenario = ScenarioWithPages(WriteBatching.Atomic);

        await using var session = scenario.Factory.OpenSession();

        session.Add(new Page("home", "Home"));
        session.Add(new Page("about", "About"));
        await session.Flush(api);

        await Assert.That(scenario.Database.Events).IsEqualTo("open");
        await Assert.That(scenario.Database.Batches).IsEqualTo(1);
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ASingleUnversionedUpdateStaysAutocommit(SessionApi api)
    {
        var scenario = ScenarioWithPages(WriteBatching.Atomic);

        scenario.Database.ReturnsRow(PageRow("home", "Home"));

        await using var session = scenario.Factory.OpenSession();
        var page = await session.Get<Page, string>(api, "home");

        page!.Retitle("Start");
        await session.Flush(api);

        await Assert.That(scenario.Database.Events).IsEqualTo("open");
        await Assert.That(scenario.Database.Commands[1].InTransaction).IsFalse();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnUnversionedWriteWhoseAffectedRowsAreNotReportedThrows(SessionApi api)
    {
        var scenario = ScenarioWithPages();

        scenario.Database.ReturnsRow(PageRow("home", "Home"));

        await using var session = scenario.Factory.OpenSession();
        var page = await session.Get<Page, string>(api, "home");

        page!.Retitle("Start");
        scenario.Database.AffectsRows(-1);

        var failure = await Assert
            .That(async () => await session.Flush(api))
            .Throws<InvalidOperationException>();

        await Assert.That(failure!.Message).Contains("affected rows");
    }

    private static SessionScenario ScenarioWithPages(WriteBatching? batching = null) =>
        new(
            register: catalog =>
            {
                SessionScenario.RegisterOrdersAndLabels(catalog);
                catalog.Add<PagePersistence, Page, string, PageSnapshot>();
            },
            batching: batching
        );

    private static (string Name, object? Value)[] PageRow(string slug, string title) =>
        [("slug", slug), ("title", title)];
}
