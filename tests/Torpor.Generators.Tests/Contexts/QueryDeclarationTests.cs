using System.Globalization;
using System.Linq;
using System.Threading.Tasks;

namespace Torpor.Generators.Tests.Contexts;

/// <summary>The declaration rules that slice 3 of ADR-0023 adds (Amendment 3).</summary>
public sealed class QueryDeclarationTests
{
    [Test]
    public async Task AMethodWithTwoQueryLanguagesIsTorp0077AndNotOnlyAMissingImplementation()
    {
        const string members =
            """[Query("from o in Orders select o"), Sql("SELECT {o.*} FROM {Order o}")] public partial ValueTask<IList<Order>> Both();""";

        var (_, output) = ContextHarness.RunOrderRepository(members);

        var diagnostic = ContextHarness
            .Reported(ContextSources.TradingSession, ContextSources.OrderRepositoryPart(members))
            .Single();

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0077");

        await Assert
            .That(diagnostic.GetMessage(CultureInfo.InvariantCulture))
            .StartsWith("'Both' cannot be a repository query: it has both [Query] and [Sql];");

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }
}
