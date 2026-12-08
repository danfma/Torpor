using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Torpor.Sessions.Tracking;

namespace Torpor.Tests.Sessions;

public sealed class StagedIdentifierIndexTests
{
    private const int LargeSet = 10_000;
    private const int Colliding = 4;

    [Test]
    public async Task FindsEveryIdentifierAcrossSeveralGrowths()
    {
        var entries = new Entries<int>();
        var index = new StagedIdentifierIndex<int>(entries);

        for (var id = 0; id < 5000; id++)
        {
            entries.Add(id * 3, index);
        }

        await Assert.That(index.Count).IsEqualTo(5000);

        for (var position = 0; position < 5000; position++)
        {
            await Assert.That(index.Find(position * 3)).IsEqualTo(position);
            await Assert.That(index.Find((position * 3) + 1)).IsEqualTo(-1);
        }
    }

    [Test]
    public async Task FindsNothingBeforeTheFirstAdd()
    {
        var index = new StagedIdentifierIndex<int>(new Entries<int>());

        await Assert.That(index.Find(0)).IsEqualTo(-1);
        await Assert.That(index.Find(int.MinValue)).IsEqualTo(-1);
    }

    [Test]
    public async Task KeepsEveryIdentifierThatSharesOneHashCodeApart()
    {
        var entries = new Entries<SameHash>();
        var index = new StagedIdentifierIndex<SameHash>(entries);

        for (var id = 0; id < 300; id++)
        {
            entries.Add(new SameHash(id), index);
        }

        for (var position = 0; position < 300; position++)
        {
            await Assert.That(index.Find(new SameHash(position))).IsEqualTo(position);
        }

        await Assert.That(index.Find(new SameHash(300))).IsEqualTo(-1);
    }

    [Test]
    public async Task HandlesIdentifiersWhoseHashCodeIsNegative()
    {
        var entries = new Entries<int>();
        var index = new StagedIdentifierIndex<int>(entries);

        for (var id = -2000; id < 0; id++)
        {
            entries.Add(id, index);
        }

        entries.Add(int.MinValue, index);

        for (var position = 0; position < 2000; position++)
        {
            await Assert.That(index.Find(position - 2000)).IsEqualTo(position);
        }

        await Assert.That(index.Find(int.MinValue)).IsEqualTo(2000);
        await Assert.That(index.Find(0)).IsEqualTo(-1);
    }

    [Test]
    public async Task IndexesTheDefaultOfAStructIdentifierLikeAnyOther()
    {
        var entries = new Entries<Guid>();
        var index = new StagedIdentifierIndex<Guid>(entries);

        entries.Add(Guid.Empty, index);
        entries.Add(Guid.NewGuid(), index);

        await Assert.That(index.Find(Guid.Empty)).IsEqualTo(0);
        await Assert.That(index.Find(Guid.NewGuid())).IsEqualTo(-1);
    }

    [Test]
    public async Task FindsAnIdentifierByItsOwnEqualityNotByItsInstance()
    {
        var entries = new Entries<Code>();
        var index = new StagedIdentifierIndex<Code>(entries);

        entries.Add(new Code("ab"), index);
        entries.Add(new Code("cd"), index);

        await Assert.That(index.Find(new Code("AB"))).IsEqualTo(0);
        await Assert.That(index.Find(new Code("Cd"))).IsEqualTo(1);
        await Assert.That(index.Find(new Code("ef"))).IsEqualTo(-1);
    }

    [Test]
    public async Task RefusesAnIdentifierThatIsIndexedAlreadyAndKeepsTheIndex()
    {
        var entries = new Entries<Code>();
        var index = new StagedIdentifierIndex<Code>(entries);

        entries.Add(new Code("ab"), index);

        await Assert.That(() => index.Add(new Code("AB"))).Throws<ArgumentException>();
        await Assert.That(index.Count).IsEqualTo(1);
        await Assert.That(index.Find(new Code("ab"))).IsEqualTo(0);
    }

    [Test]
    [Arguments(10000, 10)]
    [Arguments(10000, 10000)]
    [Arguments(3, 3)]
    public async Task AClearedIndexFindsNothingOfTheOldSetAndIndexesANewOneFromZero(
        int before,
        int after
    )
    {
        var entries = new Entries<int>();
        var index = new StagedIdentifierIndex<int>(entries);

        for (var id = 0; id < before; id++)
        {
            entries.Add(id, index);
        }

        index.Clear();
        entries.Clear();

        await Assert.That(index.Count).IsEqualTo(0);

        for (var id = 0; id < before; id++)
        {
            await Assert.That(index.Find(id)).IsEqualTo(-1);
        }

        for (var id = 0; id < after; id++)
        {
            entries.Add(id + before, index);
        }

        for (var position = 0; position < after; position++)
        {
            await Assert.That(index.Find(position + before)).IsEqualTo(position);
        }

        await Assert.That(index.Find(0)).IsEqualTo(-1);
    }

    [Test]
    public async Task AClearedIndexOfCollidingIdentifiersForgetsEveryOneOfThem()
    {
        var entries = new Entries<SameHash>();
        var index = new StagedIdentifierIndex<SameHash>(entries);

        for (var id = 0; id < 5; id++)
        {
            entries.Add(new SameHash(id), index);
        }

        index.Clear();

        for (var id = 0; id < 5; id++)
        {
            await Assert.That(index.Find(new SameHash(id))).IsEqualTo(-1);
        }
    }

    [Test]
    public async Task AnIndexClearedWhileMostlyEmptyForgetsEntryByEntryAndStartsAgainFromZero()
    {
        var entries = new Entries<SameHash>();
        var index = new StagedIdentifierIndex<SameHash>(entries);

        // A large first set makes a large table; clearing it fills the table's share, so it is zeroed.
        for (var id = 0; id < LargeSet; id++)
        {
            entries.Add(new SameHash(id), index);
        }

        index.Clear();
        entries.Clear();

        // A few identifiers of one hash code in that large table: clearing them is far below the
        // share of the slots, so the index forgets them one by one, walking their probe path.
        for (var id = 0; id < Colliding; id++)
        {
            entries.Add(new SameHash(LargeSet + id), index);
        }

        index.Clear();
        entries.Clear();

        await Assert.That(index.Count).IsEqualTo(0);

        for (var id = 0; id < Colliding; id++)
        {
            await Assert.That(index.Find(new SameHash(LargeSet + id))).IsEqualTo(-1);
        }

        for (var id = 0; id < Colliding; id++)
        {
            entries.Add(new SameHash(-1 - id), index);
        }

        for (var position = 0; position < Colliding; position++)
        {
            await Assert.That(index.Find(new SameHash(-1 - position))).IsEqualTo(position);
        }

        await Assert.That(index.Find(new SameHash(LargeSet))).IsEqualTo(-1);
    }

    /// <summary>The entries an index reads its identifiers from: a list in the order they were added.</summary>
    private sealed class Entries<TId> : IStagedIdentifiers<TId>
        where TId : notnull, IEquatable<TId>
    {
        private readonly List<TId> _ids = [];

        public TId IdentifierAt(int index) => _ids[index];

        public void Add(TId id, StagedIdentifierIndex<TId> index)
        {
            index.Add(id);
            _ids.Add(id);
        }

        public void Clear() => _ids.Clear();
    }

    private readonly record struct SameHash(int Value) : IEquatable<SameHash>
    {
        public bool Equals(SameHash other) => Value == other.Value;

        public override int GetHashCode() => 42;
    }

    private readonly struct Code(string value) : IEquatable<Code>
    {
        private string Value { get; } = value;

        public bool Equals(Code other) =>
            string.Equals(Value, other.Value, StringComparison.OrdinalIgnoreCase);

        public override bool Equals(object? obj) => obj is Code other && Equals(other);

        public override int GetHashCode() => StringComparer.OrdinalIgnoreCase.GetHashCode(Value);

        public override string ToString() => Value;
    }
}
