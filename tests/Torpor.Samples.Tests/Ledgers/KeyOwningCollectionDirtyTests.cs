using System;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Samples.Tests.Sessions;
using Torpor.Sessions;
using TUnit.Core;
using static Torpor.Samples.Tests.Ledgers.LedgerScenario;

namespace Torpor.Samples.Tests.Ledgers;

public sealed class KeyOwningCollectionDirtyTests
{
    [Test]
    public async Task InspectingANewKeyOwningChildLeavesTheFollowingInsertUnchanged()
    {
        var direct = NewChild();
        var inspected = NewChild();

        using var directSession = direct.Session;
        using var inspectedSession = inspected.Session;

        await Assert.That(inspectedSession.IsDirty()).IsTrue();
        await Assert.That(inspectedSession.IsDirty()).IsTrue();

        directSession.Flush();
        inspectedSession.Flush();

        await Assert.That(inspectedSession.IsDirty()).IsFalse();
        await Assert.That(Statements(inspected.Scenario)).IsEqualTo(Statements(direct.Scenario));
        await Assert.That(inspected.Scenario.Database.Commands[^1].Sql).IsEqualTo(InsertPosting);

        await Assert
            .That(inspected.Scenario.Database.Commands[^1].ParameterText)
            .EndsWith($"Guid:{LedgerId}");
    }

    [Test]
    public async Task InspectingAKeyOwningOrphanLeavesTheFollowingDeleteUnchanged()
    {
        var direct = Orphan();
        var inspected = Orphan();

        using var directSession = direct.Session;
        using var inspectedSession = inspected.Session;

        await Assert.That(inspectedSession.IsDirty()).IsTrue();
        await Assert.That(inspectedSession.IsDirty()).IsTrue();

        directSession.Flush();
        inspectedSession.Flush();

        await Assert.That(inspectedSession.IsDirty()).IsFalse();
        await Assert.That(Statements(inspected.Scenario)).IsEqualTo(Statements(direct.Scenario));
        await Assert.That(inspected.Scenario.Database.Commands[^1].Sql).IsEqualTo(DeletePosting);
    }

    private static (SessionScenario Scenario, ISession Session) NewChild()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(LedgerRow(LedgerId, "Main"));

        var session = scenario.Factory.OpenSession();
        var ledger = session.Get<Ledger, Guid>(LedgerId)!;

        ledger.Post(new Posting(Id(1), "salary"));

        return (scenario, session);
    }

    private static (SessionScenario Scenario, ISession Session) Orphan()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(LedgerRow(LedgerId, "Main"));
        scenario.Database.ReturnsRow(PostingRow(Id(1), "salary"));

        var session = scenario.Factory.OpenSession();
        var ledger = session.Get<Ledger, Guid>(LedgerId)!;

        ledger.Withdraw(ledger.Postings.Single());

        return (scenario, session);
    }

    private static string Statements(SessionScenario scenario) =>
        string.Join(
            "\n",
            scenario.Database.Commands.Select(command => $"{command.Sql}: {command.ParameterText}")
        );
}
