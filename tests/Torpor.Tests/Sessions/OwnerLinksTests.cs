using System;
using System.Threading.Tasks;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Tracking;
using Torpor.Sql.Binding;

namespace Torpor.Tests.Sessions;

/// <summary>The owner links of a key-owning collection's child type (ADR-0019): growth, the one-owner rule and the refusal wording.</summary>
public sealed class OwnerLinksTests
{
    private static readonly OwnerKey Key = new();

    [Test]
    public async Task LinkingTenThousandChildrenGrowsTheArrayALogarithmicNumberOfTimes()
    {
        var links = default(OwnerLinks);
        var owner = new object();

        for (var index = 0; index < 10_000; index++)
        {
            await Assert.That(links.TryLink(index, owner, Key, out _)).IsTrue();
        }

        // Doubling from 4 reaches 10,000 in 12 steps; one array per child would be 10,000.
        await Assert.That(links.Growths).IsLessThanOrEqualTo(14);
        await Assert.That(links.OwnerOf(9_999)).IsSameReferenceAs(owner);
    }

    [Test]
    public async Task AnEntryLinkedToAnotherOwnerIsNotRelinkedAndNamesTheFirst()
    {
        var links = default(OwnerLinks);
        var (first, second) = (new object(), new object());

        links.TryLink(0, first, Key, out _);

        await Assert.That(links.TryLink(0, second, Key, out var linked)).IsFalse();
        await Assert.That(linked).IsSameReferenceAs(first);
        await Assert.That(links.OwnerOf(0)).IsSameReferenceAs(first);
        await Assert.That(links.TryLink(0, first, Key, out _)).IsTrue();
    }

    [Test]
    public async Task AClearedEntryHoldsNoOwnerAndCanBeLinkedAgain()
    {
        var links = default(OwnerLinks);
        var (first, second) = (new object(), new object());

        links.TryLink(3, first, Key, out _);
        links.Clear(3);

        await Assert.That(links.OwnerOf(3)).IsNull();
        await Assert.That(links.TryLink(3, second, Key, out _)).IsTrue();
        await Assert.That(links.OwnerOf(3)).IsSameReferenceAs(second);
    }

    [Test]
    public async Task AnEmptyLinksHoldsNoOwnerAndClearsAnythingWithoutAllocating()
    {
        var links = default(OwnerLinks);

        links.Clear(7);

        await Assert.That(links.OwnerOf(7)).IsNull();
        await Assert.That(links.Growths).IsEqualTo(0);
    }

    [Test]
    public async Task TheRefusalOfANewChildSaysItIsAlreadyInAnotherCollectionAndTheOthersSayItsRowBelongsElsewhere()
    {
        var (first, second) = (new object(), new object());

        var added = OwnerLinks.CannotChangeOwner(
            "Posting",
            1,
            true,
            "Ledger",
            "_postings",
            first,
            second,
            Key
        );

        var loaded = OwnerLinks.CannotChangeOwner(
            "Posting",
            1,
            false,
            "Ledger",
            "_postings",
            first,
            second,
            Key
        );

        var unknown = OwnerLinks.CannotChangeOwner(
            "Posting",
            1,
            false,
            "Ledger",
            "_postings",
            null,
            second,
            Key
        );

        await Assert.That(added.Message).Contains("already in the collection of Ledger");
        await Assert.That(added.Message).DoesNotContain("the key of its row");
        await Assert.That(loaded.Message).Contains("belongs to Ledger").And.Contains("cannot move");
        await Assert.That(unknown.Message).Contains("belongs to another Ledger");
    }

    private sealed class OwnerKey : ICollectionOwnerKey
    {
        public void Bind(object owner, ParameterSink sink) { }

        public void BindForInsert(object owner, ParameterSink sink) { }

        public object Identify(object owner) => owner.GetHashCode();
    }
}
