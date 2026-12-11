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
        await Assert.That(links.Capacity).IsEqualTo(0);
    }

    [Test]
    public async Task RemappingMovesEachLinkWithItsEntryAndDropsTheForgottenOnes()
    {
        var links = default(OwnerLinks);
        var (first, second, third) = (new object(), new object(), new object());

        links.TryLink(0, first, Key, out _);
        links.TryLink(2, second, Key, out _);
        links.TryLink(4, third, Key, out _);

        links.Remap([-1, 0, -1, 1, 2]);

        await Assert.That(links.OwnerOf(0)).IsNull();
        await Assert.That(links.OwnerOf(1)).IsNull();
        await Assert.That(links.OwnerOf(2)).IsSameReferenceAs(third);
        await Assert.That(links.OwnerOf(3)).IsNull();
        await Assert.That(links.OwnerOf(4)).IsNull();
    }

    [Test]
    public async Task ClearingAllForgetsEveryLinkAndKeepsTheArray()
    {
        var links = default(OwnerLinks);

        links.TryLink(1, new object(), Key, out _);
        links.ClearAll();

        await Assert.That(links.OwnerOf(1)).IsNull();
        await Assert.That(links.Capacity).IsGreaterThan(0);

        var empty = default(OwnerLinks);

        empty.ClearAll();
        empty.Remap([0, -1]);

        await Assert.That(empty.Capacity).IsEqualTo(0);
    }

    private sealed class OwnerKey : ICollectionOwnerKey
    {
        public void Bind(object owner, ParameterSink sink) { }

        public void BindForInsert(object owner, ParameterSink sink) { }

        public object Identify(object owner) => owner.GetHashCode();
    }
}
