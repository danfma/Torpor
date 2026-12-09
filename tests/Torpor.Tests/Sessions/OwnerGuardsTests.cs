using System.Threading.Tasks;
using Torpor.Sessions.Tracking;
using Torpor.Sql;
using Torpor.Tests.Sessions.Fakes;

namespace Torpor.Tests.Sessions;

/// <summary>The guard bookkeeping of ADR-0024 as one component over the entry table: who is due, who is being written, what an update after a guard writes.</summary>
public sealed class OwnerGuardsTests
{
    [Test]
    public async Task OnlyALoadedEntryWithADueGuardNeedsOne()
    {
        var (table, guards) = Tracked(2);

        guards.MarkDue(0);

        await Assert.That(guards.NeedsGuard(0, EntryState.Loaded)).IsTrue();
        await Assert.That(guards.NeedsGuard(0, EntryState.Removed)).IsFalse();
        await Assert.That(guards.NeedsGuard(1, EntryState.Loaded)).IsFalse();
        await Assert.That(guards.AnyDue).IsTrue();
        await Assert.That(table.VersionDueCount).IsEqualTo(1);
    }

    [Test]
    public async Task AGuardBeingWrittenIsNotDueAgainAndMakesTheUpdateAfterItSkipTheVersion()
    {
        var (_, guards) = Tracked(1);

        guards.MarkDue(0);

        await Assert.That(guards.VersionWriteOf(0)).IsEqualTo(VersionWrite.Checked);

        guards.StartWriting(0);
        guards.MarkDue(0);

        await Assert.That(guards.IsWriting(0)).IsTrue();
        await Assert.That(guards.NeedsGuard(0, EntryState.Loaded)).IsFalse();
        await Assert.That(guards.VersionWriteOf(0)).IsEqualTo(VersionWrite.AlreadyWritten);
        await Assert.That(guards.RequiresReturnedVersion(0)).IsTrue();
    }

    [Test]
    public async Task AGuardAddsOnePendingWriteBesideTheEntrysOwnWhileItIsBeingWritten()
    {
        var (_, guards) = Tracked(1);

        guards.MarkDue(0);

        await Assert.That(guards.PendingWritesOf(0)).IsEqualTo(0);

        guards.StartWriting(0);

        await Assert.That(guards.PendingWritesOf(0)).IsEqualTo(1);
    }

    [Test]
    public async Task RejectingAGuardBeingWrittenMakesItDueAndReleasesItsPendingWrite()
    {
        var (_, guards) = Tracked(2);

        guards.MarkDue(0);
        guards.StartWriting(0);

        await Assert.That(guards.Reject(0)).IsTrue();
        await Assert.That(guards.NeedsGuard(0, EntryState.Loaded)).IsTrue();
        await Assert.That(guards.Reject(0)).IsFalse();
        await Assert.That(guards.Reject(1)).IsFalse();
    }

    [Test]
    public async Task ClearingTheStaleGuardsKeepsTheOnesBeingWritten()
    {
        var (table, guards) = Tracked(3);

        guards.MarkDue(0);
        guards.MarkDue(1);
        guards.StartWriting(1);
        guards.ClearStale();

        await Assert.That(guards.NeedsGuard(0, EntryState.Loaded)).IsFalse();
        await Assert.That(guards.IsWriting(1)).IsTrue();
        await Assert.That(table.VersionDueCount).IsEqualTo(1);
    }

    [Test]
    public async Task ClearingWhenNothingIsFlaggedLeavesTheTableAlone()
    {
        var (table, guards) = Tracked(2);

        guards.ClearStale();

        await Assert.That(guards.AnyDue).IsFalse();
        await Assert.That(table.VersionDueCount).IsEqualTo(0);
    }

    private static (
        EntityEntryTable<Ledger, string, LedgerSnapshot> Table,
        OwnerGuards<Ledger, string, LedgerSnapshot> Guards
    ) Tracked(int count)
    {
        var table = new EntityEntryTable<Ledger, string, LedgerSnapshot>();

        for (var index = 0; index < count; index++)
        {
            table.AddLoaded(
                $"l{index}",
                new Ledger($"l{index}", "name"),
                new LedgerSnapshot("name")
            );
        }

        return (table, new OwnerGuards<Ledger, string, LedgerSnapshot>(table));
    }
}
