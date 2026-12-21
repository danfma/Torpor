using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Torpor.Sql;
using TUnit.Assertions.Enums;

namespace Torpor.Tests.Sql;

public sealed class ColumnSetTests
{
    [Test]
    public async Task DefaultIsEmpty()
    {
        var set = default(ColumnSet);

        await Assert.That(set.IsEmpty).IsTrue();
        await Assert.That(set.Count).IsEqualTo(0);
        await Assert.That(set.Contains(0)).IsFalse();
    }

    [Test]
    public async Task HoldsInlineOrdinals()
    {
        var set = new ColumnSet().With(0).With(5).With(63);

        await Assert.That(set.Count).IsEqualTo(3);
        await Assert.That(set.Contains(5)).IsTrue();
        await Assert.That(set.Contains(6)).IsFalse();
        await Assert.That(set.IsEmpty).IsFalse();
        await Assert
            .That(Enumerate(set))
            .IsEquivalentTo(Ints(0, 5, 63), CollectionOrdering.Matching);
    }

    [Test]
    public async Task HoldsOverflowOrdinals()
    {
        var set = new ColumnSet().With(2).With(64).With(130).With(63);

        await Assert.That(set.Count).IsEqualTo(4);
        await Assert.That(set.Contains(64)).IsTrue();
        await Assert.That(set.Contains(130)).IsTrue();
        await Assert.That(set.Contains(65)).IsFalse();
        await Assert.That(set.Contains(1000)).IsFalse();
        await Assert
            .That(Enumerate(set))
            .IsEquivalentTo(Ints(2, 63, 64, 130), CollectionOrdering.Matching);
    }

    [Test]
    public async Task WithDoesNotMutateTheOriginal()
    {
        var original = new ColumnSet().With(70);
        var extended = original.With(71);

        await Assert.That(original.Contains(71)).IsFalse();
        await Assert.That(extended.Contains(71)).IsTrue();
    }

    [Test]
    public async Task RejectsNegativeOrdinal()
    {
        await Assert.That(() => new ColumnSet().With(-1)).Throws<ArgumentOutOfRangeException>();
    }

    [Test]
    public async Task HoldsTheLastOrdinalBelowTheLimit()
    {
        var set = new ColumnSet().With(ColumnSet.MaxColumns - 1);

        await Assert.That(set.Contains(ColumnSet.MaxColumns - 1)).IsTrue();
        await Assert.That(set.Count).IsEqualTo(1);
    }

    [Test]
    [Arguments(ColumnSet.MaxColumns)]
    [Arguments(int.MaxValue)]
    public async Task RejectsOrdinalsAtOrAboveTheLimit(int ordinal)
    {
        await Assert
            .That(() => new ColumnSet().With(ordinal))
            .Throws<ArgumentOutOfRangeException>();
    }

    [Test]
    public async Task EqualSetsHaveEqualHashesRegardlessOfInsertionOrder()
    {
        var a = new ColumnSet().With(1).With(70).With(200);
        var b = new ColumnSet().With(200).With(70).With(1);

        await Assert.That(a == b).IsTrue();
        await Assert.That(a.Equals((object)b)).IsTrue();
        await Assert.That(a.GetHashCode()).IsEqualTo(b.GetHashCode());
        await Assert.That(a != a.With(2)).IsTrue();
    }

    [Test]
    public async Task WorksAsDictionaryKey()
    {
        var cache = new Dictionary<ColumnSet, string>
        {
            [new ColumnSet().With(1).With(99)] = "sql",
        };

        await Assert.That(cache[new ColumnSet().With(99).With(1)]).IsEqualTo("sql");
        await Assert.That(cache.ContainsKey(new ColumnSet().With(1))).IsFalse();
    }

    [Test]
    public async Task EnumerationDoesNotAllocate()
    {
        var inline = new ColumnSet().With(1).With(10).With(40);
        var overflow = inline.With(64).With(190);

        Sum(inline);
        Sum(overflow);

        var before = GC.GetAllocatedBytesForCurrentThread();
        var total = Sum(inline) + Sum(overflow);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        await Assert.That(total).IsEqualTo(51 + 51 + 254);
        await Assert.That(allocated).IsEqualTo(0L);
    }

    private static int Sum(ColumnSet set)
    {
        var total = 0;

        foreach (var ordinal in set)
        {
            total += ordinal;
        }

        return total;
    }

    private static int[] Enumerate(ColumnSet set)
    {
        var items = new List<int>();

        foreach (var ordinal in set)
        {
            items.Add(ordinal);
        }

        return [.. items];
    }

    private static int[] Ints(params int[] values) => values;
}
