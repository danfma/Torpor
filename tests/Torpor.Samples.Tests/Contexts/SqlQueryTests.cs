using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Samples.Tests.Ledgers;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Testing.Sessions;

namespace Torpor.Samples.Tests.Contexts;

/// <summary>
/// <c>[Sql]</c> methods over the fake database (ADR-0023, slice 2): what each result shape sends
/// and returns, that an entity result is tracked and identity-mapped, that a statement with no
/// result runs and discards its count, that the flush mode flushes first, and what a tenant-column
/// session does and does not do to native SQL.
/// </summary>
public sealed class SqlQueryTests
{
    private const string SelectLedgers =
        "SELECT l.\"id\", l.\"name\" FROM \"ledgers\" l WHERE l.\"id\" = $1 OR l.\"id\" = $2";

    private static readonly Guid First = Guid.Parse("a0000000-0000-0000-0000-000000000001");
    private static readonly Guid Second = Guid.Parse("a0000000-0000-0000-0000-000000000002");
    private static readonly Guid Tenant = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Foreign = Guid.Parse("22222222-2222-2222-2222-222222222222");

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnEntityResultSendsTheSqlTracksItsRowsAndIdentityMapsThem(SessionApi api)
    {
        var scenario = LedgerScenario.Open();
        await using var session = scenario.Factory.OpenSession();
        var ledgers = new LedgerBook(session).Ledgers;

        scenario.Database.ReturnsRows(
            LedgerScenario.LedgerRow(First, "a"),
            [
                [Second, "b"],
                [First, "a"],
            ]
        );

        var found = await ledgers.Of(First, Second);

        await Assert.That(found).Count().IsEqualTo(3);
        await Assert.That(found[2]).IsSameReferenceAs(found[0]);

        var command = scenario.Database.Commands.Single();

        await Assert.That(command.Sql).IsEqualTo(SelectLedgers);
        await Assert.That(command.ParameterText).IsEqualTo($"Guid:{First} | Guid:{Second}");

        // Tracked: the identity map answers, so no statement is sent.
        await Assert.That(session.Get<Ledger, Guid>(First)).IsSameReferenceAs(found[0]);
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);

        _ = api;
    }

    [Test]
    public async Task ZeroOrOneRowGivesNullOrTheEntityAndTwoDistinctRowsAreNonUnique()
    {
        var scenario = LedgerScenario.Open();
        await using var session = scenario.Factory.OpenSession();
        var ledgers = new LedgerBook(session).Ledgers;
        var columns = new[] { "id", "name" };

        scenario.Database.ReturnsNoRow(columns);
        scenario.Database.ReturnsRow(LedgerScenario.LedgerRow(First, "one"));
        scenario.Database.ReturnsRows(
            LedgerScenario.LedgerRow(First, "one"),
            [
                [Second, "two"],
            ]
        );

        await Assert.That(await ledgers.Find(First)).IsNull();
        await Assert.That((await ledgers.Find(First))!.Id).IsEqualTo(First);

        await Assert
            .That(async () => await ledgers.Find(First))
            .Throws<Torpor.Sessions.Queries.NonUniqueResultException>();
    }

    /// <summary>The type promises one row: none is an error that names the method.</summary>
    [Test]
    public async Task AnExactlyOneRowResultThrowsNamingTheMethodWhenNoRowComes()
    {
        var scenario = LedgerScenario.Open();
        await using var session = scenario.Factory.OpenSession();
        var ledgers = new LedgerBook(session).Ledgers;

        scenario.Database.ReturnsNoRow(["id", "name"]);

        await Assert
            .That(async () => await ledgers.Required(First))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("LedgerBook.LedgerRepository.Required found no row");
    }

    [Test]
    public async Task AScalarAndAScalarListAreReadAsSingleValues()
    {
        var scenario = LedgerScenario.Open();
        await using var session = scenario.Factory.OpenSession();
        var ledgers = new LedgerBook(session).Ledgers;

        scenario.Database.ReturnsRow([("count", 3L)]);
        scenario.Database.ReturnsRow([("max", First)]);
        scenario.Database.ReturnsRow([("max", null)]);
        scenario.Database.ReturnsRows(
            [("id", First)],
            [
                [Second],
            ]
        );
        scenario.Database.ReturnsRow([("count", null)]);

        await Assert.That(await ledgers.CountAll()).IsEqualTo(3L);
        await Assert.That(await ledgers.Newest()).IsEqualTo(First);
        await Assert.That(await ledgers.Newest()).IsNull();
        await Assert.That(string.Join(",", await ledgers.Ids())).IsEqualTo($"{First},{Second}");

        await Assert
            .That(async () => await ledgers.CountAll())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("found no row, or a NULL");

        await Assert
            .That(scenario.Database.Commands.Select(command => command.Sql))
            .Contains("SELECT count(*) FROM \"ledgers\"");
    }

    [Test]
    public async Task AClassResultIsANewObjectPerRowAndNothingIsTracked()
    {
        var scenario = LedgerScenario.Open();
        await using var session = scenario.Factory.OpenSession();
        var ledgers = new LedgerBook(session).Ledgers;

        scenario.Database.ReturnsRow([("name", "first")]);
        scenario.Database.ReturnsRows(
            [("name", "a")],
            [
                ["b"],
            ]
        );
        scenario.Database.ReturnsNoRow(["name"]);
        scenario.Database.ReturnsNoRow(["id", "name"]);

        var one = await ledgers.LabelOf(First);
        var many = await ledgers.Labels();

        await Assert.That(one).IsEqualTo(new LedgerLabel("first"));
        await Assert.That(string.Join(",", many.Select(label => label.Name))).IsEqualTo("a,b");
        await Assert.That(await ledgers.LabelOf(First)).IsNull();
        await Assert.That(session.Get<Ledger, Guid>(First)).IsNull();
    }

    /// <summary>A statement with no result runs <c>ExecuteUpdate</c>; the count is discarded.</summary>
    [Test]
    public async Task AStatementWithNoResultRunsAndDiscardsTheCount()
    {
        var scenario = LedgerScenario.Open();
        await using var session = scenario.Factory.OpenSession();
        var ledgers = new LedgerBook(session).Ledgers;

        await ledgers.Purge(First);

        var command = scenario.Database.Commands.Single();

        await Assert.That(command.Sql).IsEqualTo("DELETE FROM \"ledgers\" WHERE \"id\" = $1");
        await Assert.That(command.ParameterText).IsEqualTo($"Guid:{First}");
    }

    [Test]
    public async Task AFlushModeOfAutoFlushesPendingWritesBeforeTheStatement()
    {
        var scenario = LedgerScenario.Open();
        await using var session = scenario.Factory.OpenSession();
        var ledgers = new LedgerBook(session).Ledgers;

        scenario.Database.ReturnsRow([("count", 1L)]);

        ledgers.Add(new Ledger(First, "pending"));
        _ = await ledgers.CountAll();

        await Assert
            .That(string.Join("|", scenario.Database.Commands.Select(command => command.Sql)))
            .IsEqualTo($"{LedgerScenario.InsertLedger}|SELECT count(*) FROM \"ledgers\"");
    }

    [Test]
    public async Task ACancelledTokenSendsNothing()
    {
        var scenario = LedgerScenario.Open();
        await using var session = scenario.Factory.OpenSession();
        var ledgers = new LedgerBook(session).Ledgers;
        using var cancelled = new CancellationTokenSource();

        await cancelled.CancelAsync();

        await Assert
            .That(async () => await ledgers.CountAll(cancelled.Token))
            .Throws<OperationCanceledException>();

        await Assert.That(scenario.Database.Commands).IsEmpty();
    }

    /// <summary>
    /// A tenant-column session adds no predicate to native SQL (ADR-0013, Decision 7), and an entity
    /// result is guarded: a row of another tenant is refused, a scalar is the author's own.
    /// </summary>
    [Test]
    public async Task ATenantSessionAddsNoPredicateGuardsEntityRowsAndLeavesScalarsAlone()
    {
        var scenario = LedgerScenario.OpenTenant();
        await using var session = scenario.Factory.OpenSession(TenantIdentifier.From(Tenant));
        var ledgers = new LedgerBook(session).TenantLedgers;

        scenario.Database.ReturnsRow([("id", First), ("tenant_id", Tenant)]);
        scenario.Database.ReturnsRow([("id", Second), ("tenant_id", Foreign)]);
        scenario.Database.ReturnsRow([("count", 9L)]);

        await Assert.That((await ledgers.Every()).Single().Id).IsEqualTo(First);

        await Assert.That(async () => await ledgers.Every()).Throws<TenantMismatchException>();

        await Assert.That(await ledgers.CountEvery()).IsEqualTo(9L);

        await Assert
            .That(string.Join("|", scenario.Database.Commands.Select(command => command.Sql)))
            .IsEqualTo(
                "SELECT t.\"id\", t.\"tenant_id\" FROM \"tenant_ledgers\" t|SELECT t.\"id\", t.\"tenant_id\" FROM \"tenant_ledgers\" t|SELECT count(*) FROM \"tenant_ledgers\""
            );
    }
}
