using System.Threading.Tasks;
using Torpor.Sessions.Collections;
using Torpor.Sql.Binding;

namespace Torpor.Tests.Sessions;

/// <summary>The one wording of the refusals of a child that would change its owner (ADR-0019, Decision 5).</summary>
public sealed class OwnerChangeRefusalTests
{
    private static readonly OwnerKey Key = new();

    [Test]
    public async Task ANewChildIsSaidToBeAlreadyInTheCollectionOfAnotherOwner()
    {
        var (first, second) = (new object(), new object());

        var refusal = OwnerChangeRefusal.AlreadyInAnotherCollection(
            "Posting",
            1,
            "Ledger",
            "_postings",
            first,
            second,
            Key
        );

        await Assert.That(refusal.Message).Contains("already in the collection of Ledger");
        await Assert.That(refusal.Message).DoesNotContain("the key of its row");
    }

    [Test]
    public async Task ALoadedChildIsSaidToBelongToItsRowsOwnerOrToAnotherOne()
    {
        var (first, second) = (new object(), new object());

        var known = OwnerChangeRefusal.BelongsToAnotherOwner(
            "Posting",
            1,
            "Ledger",
            "_postings",
            first,
            second,
            Key
        );

        var unknown = OwnerChangeRefusal.BelongsToAnotherOwner(
            "Posting",
            1,
            "Ledger",
            "_postings",
            null,
            second,
            Key
        );

        await Assert.That(known.Message).Contains("belongs to Ledger").And.Contains("cannot move");
        await Assert.That(unknown.Message).Contains("belongs to another Ledger");
    }

    [Test]
    public async Task AnUnseenChildIsSaidToHaveAnOwnerNobodyVerified()
    {
        var refusal = OwnerChangeRefusal.UnseenChild(
            "Posting",
            1,
            "Ledger",
            "_postings",
            new object(),
            Key
        );

        await Assert
            .That(refusal.Message)
            .Contains("deleted by its identifier without being loaded");
    }

    private sealed class OwnerKey : ICollectionOwnerKey
    {
        public void Bind(object owner, ParameterSink sink) { }

        public void BindForInsert(object owner, ParameterSink sink) { }

        public object Identify(object owner) => owner.GetHashCode();
    }
}
