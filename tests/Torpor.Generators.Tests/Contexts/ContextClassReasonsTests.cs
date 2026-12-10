using System;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Generators.Contexts;
using Torpor.Generators.Contexts.Binding;

namespace Torpor.Generators.Tests.Contexts;

/// <summary>
/// The sentence TORP0072 gives for each rule a class can break: every kind has one of its own, so
/// a kind added later cannot borrow another's.
/// </summary>
public sealed class ContextClassReasonsTests
{
    [Test]
    public async Task EveryKindHasAReasonOfItsOwn()
    {
        var kinds = Enum.GetValues<ContextClassProblemKind>();
        var unlisted = new ContextClassProblem((ContextClassProblemKind)(-1));
        var unknown = ContextClassReasons.Of(unlisted);

        var reasons = kinds
            .Select(kind => ContextClassReasons.Of(new ContextClassProblem(kind, "Exception")))
            .ToList();

        await Assert.That(reasons.Distinct().Count()).IsEqualTo(kinds.Length);
        await Assert.That(reasons).DoesNotContain(unknown);

        await Assert
            .That(reasons.All(reason => reason.StartsWith("it ", StringComparison.Ordinal)))
            .IsTrue();
    }
}
