using System;
using System.Threading.Tasks;
using Torpor.Sessions.Loading;
using Torpor.Sessions.Tracking;
using Torpor.Sessions.Writes;
using Torpor.Tests.Conversion.Fakes;
using Torpor.Tests.Sessions.Fakes;
using Torpor.Tests.Sql.Providers;
using TUnit.Assertions.Enums;
using static Torpor.Tests.Sessions.Fakes.Widgets;

namespace Torpor.Tests.Sessions;

/// <summary>
/// The tracker's side of the guard phase (ADR-0024, Decision 3): which entries guard, what a guard
/// prepares, how the same owner's column update after it is bound, and what an accepted or rejected
/// flush does with the version-due flag and the version.
/// </summary>
public sealed class EntityTrackerVersionGuardTests
{
    [Test]
    public async Task AnEntryThatIsNotDueHasNoGuard()
    {
        var (tracker, _) = Counter();

        await Assert.That(tracker.HasWrite(WriteKind.VersionOnly, 0)).IsFalse();
        await Assert.That(tracker.NextWrite(WriteKind.VersionOnly, 0).Exists).IsFalse();
    }

    [Test]
    public async Task ADueEntryHasOneGuardThatLeavesItLoadedWithNoColumnUpdate()
    {
        var (tracker, ledger) = Counter();

        await Assert.That(tracker.MarkVersionDue(ledger)).IsTrue();

        await Assert.That(tracker.HasWrite(WriteKind.VersionOnly, 0)).IsTrue();

        var guard = tracker.NextWrite(WriteKind.VersionOnly, 0);

        await Assert.That(guard.Kind).IsEqualTo(WriteKind.VersionOnly);
        await Assert.That(guard.Index).IsEqualTo(0);
        await Assert.That(guard.Changes.IsEmpty).IsTrue();
        await Assert.That(tracker.HasWrite(WriteKind.Update, 0)).IsFalse();
        await Assert.That(tracker.HasWrite(WriteKind.VersionOnly, 0)).IsFalse();
        await Assert.That(tracker.NextWrite(WriteKind.VersionOnly, 0).Exists).IsFalse();
    }

    [Test]
    public async Task ARemovedEntityNeverGuardsEvenWithTheFlagLeftOver()
    {
        var (tracker, ledger) = Counter();

        await Assert.That(tracker.MarkVersionDue(ledger)).IsTrue();
        tracker.Delete(ledger);

        await Assert.That(tracker.HasWrite(WriteKind.VersionOnly, 0)).IsFalse();
        await Assert.That(tracker.NextWrite(WriteKind.Delete, 0).Exists).IsTrue();
    }

    [Test]
    public async Task AGuardIsBoundAsAnEmptyCheckedUpdateOfTheCounter()
    {
        var (tracker, ledger) = Counter();

        await Assert.That(tracker.MarkVersionDue(ledger)).IsTrue();

        var text = Prepare(tracker, tracker.NextWrite(WriteKind.VersionOnly, 0));

        await Assert
            .That(text)
            .IsEqualTo(
                "UPDATE \"ledgers\" SET \"version\" = $1 WHERE \"id\" = $2 AND \"version\" = $3"
            );

        await Assert
            .That(ledger.Binds)
            .IsEquivalentTo(["empty Checked"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task TheColumnUpdateAfterAGuardIsBoundWithNoVersionWrite()
    {
        var (tracker, ledger) = Counter();

        ledger.Name = "renamed";
        await Assert.That(tracker.MarkVersionDue(ledger)).IsTrue();

        _ = Prepare(tracker, tracker.NextWrite(WriteKind.VersionOnly, 0));

        var text = Prepare(tracker, tracker.NextWrite(WriteKind.Update, 0));

        await Assert.That(text).IsEqualTo("UPDATE \"ledgers\" SET \"name\" = $1 WHERE \"id\" = $2");
        await Assert
            .That(ledger.Binds)
            .IsEquivalentTo(["empty Checked", "set AlreadyWritten"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task AColumnUpdateWithNoGuardStillChecksTheVersion()
    {
        var (tracker, ledger) = Counter();

        ledger.Name = "renamed";

        var text = Prepare(tracker, tracker.NextWrite(WriteKind.Update, 0));

        await Assert
            .That(text)
            .IsEqualTo(
                "UPDATE \"ledgers\" SET \"name\" = $1, \"version\" = $2 WHERE \"id\" = $3 AND \"version\" = $4"
            );

        await Assert
            .That(ledger.Binds)
            .IsEquivalentTo(["set Checked"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task AnAcceptedGuardAdvancesTheCounterOnceAndSettlesTheEntry()
    {
        var (tracker, ledger) = Counter();

        await Assert.That(tracker.MarkVersionDue(ledger)).IsTrue();
        tracker.NextWrite(WriteKind.VersionOnly, 0);
        tracker.AcceptWrites();

        await Assert.That(ledger.Version).IsEqualTo(1);
        await Assert.That(tracker.HasWrite(WriteKind.VersionOnly, 0)).IsFalse();
        await Assert.That(tracker.HasWrite(WriteKind.Update, 0)).IsFalse();
    }

    [Test]
    public async Task AnAcceptedGuardAndColumnUpdateAdvanceTheCounterOnceAndLeaveNothingPending()
    {
        var (tracker, ledger) = Counter();

        ledger.Name = "renamed";
        await Assert.That(tracker.MarkVersionDue(ledger)).IsTrue();
        tracker.NextWrite(WriteKind.VersionOnly, 0);
        tracker.NextWrite(WriteKind.Update, 0);
        tracker.AcceptWrites();

        await Assert.That(ledger.Version).IsEqualTo(1);
        await Assert.That(tracker.HasWrite(WriteKind.VersionOnly, 0)).IsFalse();
        await Assert.That(tracker.HasWrite(WriteKind.Update, 0)).IsFalse();

        // The pending-write count balanced: a later flush is still accepted.
        ledger.Name = "again";
        tracker.NextWrite(WriteKind.Update, 0);
        tracker.AcceptWrites();

        await Assert.That(ledger.Version).IsEqualTo(2);
        await Assert.That(tracker.HasWrite(WriteKind.Update, 0)).IsFalse();
    }

    [Test]
    public async Task ARejectedGuardLeavesNothingDueAndTheNextPassMakesItDueAgain()
    {
        var (tracker, ledger) = Counter();

        await Assert.That(tracker.MarkVersionDue(ledger)).IsTrue();
        tracker.NextWrite(WriteKind.VersionOnly, 0);
        tracker.RejectWrites();

        await Assert.That(ledger.Version).IsEqualTo(0);
        await Assert.That(tracker.HasWrite(WriteKind.VersionOnly, 0)).IsFalse();

        // The cascade pass of the next flush recomputes it from the bag, which is still modified.
        await Assert.That(tracker.MarkVersionDue(ledger)).IsTrue();
        await Assert.That(tracker.NextWrite(WriteKind.VersionOnly, 0).Exists).IsTrue();

        tracker.AcceptWrites();

        await Assert.That(ledger.Version).IsEqualTo(1);
    }

    [Test]
    public async Task ARejectedGuardLeavesTheColumnUpdatePendingAndBalancesTheCount()
    {
        var (tracker, ledger) = Counter();

        ledger.Name = "renamed";
        await Assert.That(tracker.MarkVersionDue(ledger)).IsTrue();
        tracker.NextWrite(WriteKind.VersionOnly, 0);
        tracker.NextWrite(WriteKind.Update, 0);
        tracker.RejectWrites();

        await Assert.That(tracker.HasWrite(WriteKind.VersionOnly, 0)).IsFalse();
        await Assert.That(tracker.HasWrite(WriteKind.Update, 0)).IsTrue();
        await Assert.That(tracker.MarkVersionDue(ledger)).IsTrue();

        tracker.NextWrite(WriteKind.VersionOnly, 0);
        tracker.NextWrite(WriteKind.Update, 0);
        tracker.AcceptWrites();

        await Assert.That(ledger.Version).IsEqualTo(1);
        await Assert.That(tracker.HasWrite(WriteKind.Update, 0)).IsFalse();
    }

    [Test]
    public async Task OnlyAGeneratedVersionReturnsAVersionFromAGuard()
    {
        var (counter, _) = Counter();
        var (generated, _) = Generated();

        await Assert.That(counter.ReturnsVersion(WriteKind.VersionOnly)).IsFalse();
        await Assert.That(generated.ReturnsVersion(WriteKind.VersionOnly)).IsTrue();
    }

    [Test]
    public async Task AGuardOnlyEntryOfAGeneratedVersionNeedsItsReturnedVersionToBeAccepted()
    {
        var (tracker, ledger) = Generated();

        await Assert.That(tracker.MarkVersionDue(ledger)).IsTrue();
        tracker.NextWrite(WriteKind.VersionOnly, 0);

        await Assert
            .That(() => tracker.AcceptWrites())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("did not read versions");

        await Assert.That(ledger.RowVersion).IsEqualTo(0u);
    }

    [Test]
    public async Task AnAcceptedGeneratedGuardAdoptsTheReturnedVersion()
    {
        var (tracker, ledger) = Generated();

        await Assert.That(tracker.MarkVersionDue(ledger)).IsTrue();
        tracker.VerifyReturnedVersion(
            tracker.NextWrite(WriteKind.VersionOnly, 0),
            affected: 1,
            returned: true,
            version: 41
        );

        await Assert.That(ledger.RowVersion).IsEqualTo(0u);

        tracker.AcceptWrites();

        await Assert.That(ledger.RowVersion).IsEqualTo(41u);
    }

    [Test]
    public async Task AGeneratedGuardAndColumnUpdateAdoptTheLastReturnedVersion()
    {
        var (tracker, ledger) = Generated();

        ledger.Name = "renamed";
        await Assert.That(tracker.MarkVersionDue(ledger)).IsTrue();
        tracker.VerifyReturnedVersion(
            tracker.NextWrite(WriteKind.VersionOnly, 0),
            affected: 1,
            returned: true,
            version: 41
        );

        tracker.VerifyReturnedVersion(
            tracker.NextWrite(WriteKind.Update, 0),
            affected: 1,
            returned: true,
            version: 41
        );

        tracker.AcceptWrites();

        await Assert.That(ledger.RowVersion).IsEqualTo(41u);
    }

    [Test]
    public async Task AVersionReturnedToARejectedGuardIsNotTakenByTheNextFlush()
    {
        var (tracker, ledger) = Generated();

        await Assert.That(tracker.MarkVersionDue(ledger)).IsTrue();
        tracker.VerifyReturnedVersion(
            tracker.NextWrite(WriteKind.VersionOnly, 0),
            affected: 1,
            returned: true,
            version: 41
        );

        tracker.RejectWrites();
        await Assert.That(tracker.MarkVersionDue(ledger)).IsTrue();
        tracker.NextWrite(WriteKind.VersionOnly, 0);

        await Assert.That(() => tracker.AcceptWrites()).Throws<InvalidOperationException>();
        await Assert.That(ledger.RowVersion).IsEqualTo(0u);
    }

    private static string Prepare(
        EntityTracker<
            Ledger,
            string,
            LedgerSnapshot,
            CounterLedgerPersistence,
            NoOwnership<Ledger>
        > tracker,
        PendingWrite write
    ) => tracker.PrepareWrite(write, new InertParameters(), new NoopBinder());

    internal static (
        EntityTracker<
            Ledger,
            string,
            LedgerSnapshot,
            CounterLedgerPersistence,
            NoOwnership<Ledger>
        > Tracker,
        Ledger Ledger
    ) Counter()
    {
        var tracker = new EntityTracker<
            Ledger,
            string,
            LedgerSnapshot,
            CounterLedgerPersistence,
            NoOwnership<Ledger>
        >(Statements(CounterLedgerPersistence.Shape), 0, AssociationLoaders.None, default);

        return (tracker, Row(tracker, "a", "first"));
    }

    internal static (
        EntityTracker<
            Ledger,
            string,
            LedgerSnapshot,
            GeneratedLedgerPersistence,
            NoOwnership<Ledger>
        > Tracker,
        Ledger Ledger
    ) Generated()
    {
        var tracker = new EntityTracker<
            Ledger,
            string,
            LedgerSnapshot,
            GeneratedLedgerPersistence,
            NoOwnership<Ledger>
        >(Statements(GeneratedLedgerPersistence.Shape), 0, AssociationLoaders.None, default);

        return (tracker, Row(tracker, "a", "first"));
    }
}
