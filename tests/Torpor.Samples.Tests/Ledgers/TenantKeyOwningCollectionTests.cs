using System;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Testing.Sessions;
using static Torpor.Samples.Tests.Ledgers.LedgerScenario;

namespace Torpor.Samples.Tests.Ledgers;

/// <summary>A key-owning collection (ADR-0019) whose owner and child both use Torpor's own <c>TenantId(...)</c> (ADR-0013).</summary>
public sealed class TenantKeyOwningCollectionTests
{
    private static readonly Guid Tenant = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Foreign = Guid.Parse("22222222-2222-2222-2222-222222222222");

    [Test]
    public async Task ATrackedMemberWhoseTenantWasChangedIsDirtyAndFlushRefusesIt()
    {
        var scenario = OpenTenant();

        scenario.Database.ReturnsRow([("id", LedgerId), ("tenant_id", Tenant)]);
        scenario.Database.ReturnsRow([("id", Id(1)), ("tenant_id", Tenant)]);

        using var session = scenario.Factory.OpenSession(TenantIdentifier.From(Tenant));
        var ledger = session.Get<TenantLedger, Guid>(LedgerId)!;
        var posting = ledger.Postings.Single();

        posting.BelongTo(Foreign);

        await Assert.That(session.IsDirty()).IsTrue();
        await Assert.That(session.IsDirty()).IsTrue();
        await Assert.That(scenario.Database.Commands.Count).IsEqualTo(2);
        await Assert.That(session.Flush).Throws<TenantMismatchException>();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ANewTenantParentAndChildInsertWithTheSessionsTenantAndTheParentsKey(
        SessionApi api
    )
    {
        var scenario = OpenTenant();

        await using var session = scenario.Factory.OpenSession(TenantIdentifier.From(Tenant));
        var ledger = new TenantLedger(LedgerId);

        ledger.PostingList.Add(new TenantPosting(Id(1)));
        session.Add(ledger);
        await session.Flush(api);

        var inserts = scenario
            .Database.Commands.Where(command =>
                command.Sql.StartsWith("INSERT", StringComparison.Ordinal)
            )
            .ToList();

        await Assert
            .That(inserts[0].Sql)
            .IsEqualTo("INSERT INTO \"tenant_ledgers\" (\"id\", \"tenant_id\") VALUES ($1, $2)");

        await Assert
            .That(inserts[1].Sql)
            .IsEqualTo(
                "INSERT INTO \"tenant_postings\" (\"id\", \"tenant_id\", \"ledger_id\") VALUES ($1, $2, $3)"
            );

        await Assert
            .That(inserts[1].ParameterText)
            .IsEqualTo($"Guid:{Id(1)} | Guid:{Tenant} | Guid:{LedgerId}");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ALoadedTenantParentsCollectionLoadsByKeyAndTenant(SessionApi api)
    {
        var scenario = OpenTenant();

        scenario.Database.ReturnsRow([("id", LedgerId), ("tenant_id", Tenant)]);
        scenario.Database.ReturnsRow([("id", Id(1)), ("tenant_id", Tenant)]);

        await using var session = scenario.Factory.OpenSession(TenantIdentifier.From(Tenant));
        var ledger = (await session.Get<TenantLedger, Guid>(api, LedgerId))!;

        await session.Initialize(api, ledger.Postings);

        var select = scenario.Database.Commands[1];

        await Assert
            .That(select.Sql)
            .IsEqualTo(
                "SELECT \"id\", \"tenant_id\" FROM \"tenant_postings\" WHERE \"ledger_id\" = $1 AND \"tenant_id\" = $2"
            );

        await Assert.That(ledger.PostingList.Single().Id).IsEqualTo(Id(1));
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AChildOfAnotherTenantIsRefusedBeforeAnySql(SessionApi api)
    {
        var scenario = OpenTenant();

        await using var session = scenario.Factory.OpenSession(TenantIdentifier.From(Tenant));
        var ledger = new TenantLedger(LedgerId);
        var posting = new TenantPosting(Id(1));

        posting.BelongTo(Foreign);
        ledger.PostingList.Add(posting);
        session.Add(ledger);

        await Assert.That(async () => await session.Flush(api)).Throws<TenantMismatchException>();

        await Assert.That(scenario.Database.Commands).IsEmpty();
    }

    /// <summary>
    /// A loaded owner whose tenant changed is refused by the flush's own ownership check before any
    /// write; that check, not the child's <c>INSERT</c> binding, is what keeps its children out.
    /// </summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task TheFlushRefusesAnOwnerOfAnotherTenantBeforeAnyWrite(SessionApi api)
    {
        var scenario = OpenTenant();

        scenario.Database.ReturnsRow([("id", LedgerId), ("tenant_id", Tenant)]);

        await using var session = scenario.Factory.OpenSession(TenantIdentifier.From(Tenant));
        var ledger = (await session.Get<TenantLedger, Guid>(api, LedgerId))!;

        ledger.BelongTo(Foreign);
        ledger.PostingList.Add(new TenantPosting(Id(1)));

        var commands = scenario.Database.Commands.Count;

        await Assert.That(async () => await session.Flush(api)).Throws<TenantMismatchException>();

        await Assert.That(scenario.Database.Commands.Count).IsEqualTo(commands);
    }
}
