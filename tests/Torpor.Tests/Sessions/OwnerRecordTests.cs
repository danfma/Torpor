using System.Threading.Tasks;
using Torpor.Sessions.Collections;

namespace Torpor.Tests.Sessions;

/// <summary>
/// The pass's record of one owner's membership changes (ADR-0024, Decision 3): saved and restored
/// around each owner's visit, so a nested owner can neither reset nor leak into its outer owner's.
/// </summary>
public sealed class OwnerRecordTests
{
    [Test]
    public async Task AnOwnerWithNoChangeEndsWithAnEmptyRecord()
    {
        var pass = new CollectionCascadePass(null!);

        var saved = pass.BeginOwner();

        await Assert.That(pass.EndOwner(saved)).IsFalse();
    }

    [Test]
    public async Task AChangeIsRecordedForTheOwnerBeingVisited()
    {
        var pass = new CollectionCascadePass(null!);

        var saved = pass.BeginOwner();

        pass.RecordMembershipChange(true);
        pass.RecordMembershipChange(false);

        await Assert.That(pass.EndOwner(saved)).IsTrue();
    }

    [Test]
    public async Task ANestedOwnerStartsEmptyAndNeverResetsOrLeaksIntoTheOuterOnesRecord()
    {
        var pass = new CollectionCascadePass(null!);
        var outer = pass.BeginOwner();

        pass.RecordMembershipChange(true);

        var nested = pass.BeginOwner();

        await Assert.That(pass.EndOwner(nested)).IsFalse();

        // The nested owner changed nothing, and the outer one still holds its change.
        await Assert.That(pass.EndOwner(outer)).IsTrue();
    }

    [Test]
    public async Task ANestedChangeDoesNotMakeTheOuterOwnerDue()
    {
        var pass = new CollectionCascadePass(null!);
        var outer = pass.BeginOwner();
        var nested = pass.BeginOwner();

        pass.RecordMembershipChange(true);

        await Assert.That(pass.EndOwner(nested)).IsTrue();
        await Assert.That(pass.EndOwner(outer)).IsFalse();
    }

    [Test]
    public async Task ThePassKnowsWhetherAnyOwnerWasDueUntilItBeginsAgain()
    {
        var pass = new CollectionCascadePass(null!);

        await Assert.That(pass.GuardsDue).IsFalse();

        pass.RecordMembershipChange(false);

        await Assert.That(pass.GuardsDue).IsFalse();

        pass.RecordMembershipChange(true);

        await Assert.That(pass.GuardsDue).IsTrue();
    }
}
