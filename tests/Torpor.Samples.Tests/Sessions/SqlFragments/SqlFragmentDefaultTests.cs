using System;
using System.Threading.Tasks;
using Torpor.Sessions.Queries;

namespace Torpor.Samples.Tests.Sessions.SqlFragments;

/// <summary>
/// <c>default(SqlFragment)</c> is an unassigned part, not an empty one (ADR-0042, Decision 1), so a
/// condition nobody set cannot vanish from a statement.
/// </summary>
public sealed class SqlFragmentDefaultTests
{
    [Test]
    public async Task ADefaultFragmentThrowsWhereverItIsUsed()
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var set = SqlFragment.Of($"a");

        await Assert
            .That(() => _ = default(SqlFragment).IsEmpty)
            .Throws<InvalidOperationException>();

        await Assert
            .That(() => session.CreateSQLQuery($"{default(SqlFragment)}"))
            .Throws<InvalidOperationException>();

        await Assert.That(scenario.Database.StatementsDisposed).IsEqualTo(1);

        await Assert
            .That(() => SqlFragment.Of($"{default(SqlFragment)}"))
            .Throws<InvalidOperationException>();

        await Assert.That(() => SqlFragment.And(set, default)).Throws<InvalidOperationException>();

        await Assert.That(() => SqlFragment.Or(set, default)).Throws<InvalidOperationException>();

        await Assert
            .That(() => SqlFragment.Where(default, set))
            .Throws<InvalidOperationException>();
    }

    [Test]
    public async Task EmptyAndATextlessFragmentAreEmpty()
    {
        await Assert.That(SqlFragment.Empty.IsEmpty).IsTrue();
        await Assert.That(SqlFragment.Of($"").IsEmpty).IsTrue();
        await Assert.That(SqlFragment.And(SqlFragment.Empty).IsEmpty).IsTrue();
        await Assert.That(SqlFragment.Of($"a").IsEmpty).IsFalse();
        await Assert.That(SqlFragment.Of($"{1}").IsEmpty).IsFalse();
    }
}
