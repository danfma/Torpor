using System;
using System.Threading.Tasks;
using Torpor.Sessions.Queries.Criteria;
using Torpor.Sql;

namespace Torpor.Allocations.Tests;

/// <summary>
/// Pins that the logical operators on <see cref="Criterion{TEntity}"/> allocate exactly what the
/// matching <see cref="Restrictions"/> calls allocate (ADR-0038, Decision 2).
/// </summary>
[NotInParallel]
public sealed class CriterionOperatorAllocationTests
{
    private const int Warmups = 4;
    private const int Repeats = 3;

    private static readonly EntityShape Shape = EntityShape.Create(
        TableName.From("widgets"),
        ["id"],
        ["id"]
    );

    private static readonly Column<object, int> Id = Column<object, int>.Generated(
        Shape,
        0,
        "C0",
        static (value, sink) => sink.Add(value),
        static (reader, ordinal) => reader.GetInt32(ordinal)
    );

    private static readonly Criterion<object> A = Id.Eq(1);
    private static readonly Criterion<object> B = Id.Eq(2);
    private static readonly Criterion<object> C = Id.Eq(3);

    private static Criterion<object>? _built;

    [Test]
    public Task AndAllocatesAsRestrictionsDoes() =>
        AssertSameBytes(static () => _built = A & B, static () => _built = Restrictions.And(A, B));

    [Test]
    public Task OrAllocatesAsRestrictionsDoes() =>
        AssertSameBytes(static () => _built = A | B, static () => _built = Restrictions.Or(A, B));

    [Test]
    public Task NotAllocatesAsRestrictionsDoes() =>
        AssertSameBytes(static () => _built = !A, static () => _built = Restrictions.Not(A));

    [Test]
    public Task ShortCircuitFormsAllocateAsNestedRestrictionsDo() =>
        AssertSameBytes(
            static () => _built = A && (B || !C),
            static () => _built = Restrictions.And(A, Restrictions.Or(B, Restrictions.Not(C)))
        );

    private static async Task AssertSameBytes(Action operators, Action restrictions)
    {
        var expected = Smallest(restrictions);
        var actual = Smallest(operators);

        await Assert.That(expected).IsGreaterThan(0);
        await Assert.That(actual).IsEqualTo(expected);
    }

    private static long Smallest(Action step)
    {
        for (var warmup = 0; warmup < Warmups; warmup++)
        {
            FlushMeter.BytesAllocatedBy(step);
        }

        var smallest = FlushMeter.BytesAllocatedBy(step);

        for (var repeat = 1; repeat < Repeats; repeat++)
        {
            smallest = Math.Min(smallest, FlushMeter.BytesAllocatedBy(step));
        }

        return smallest;
    }
}
