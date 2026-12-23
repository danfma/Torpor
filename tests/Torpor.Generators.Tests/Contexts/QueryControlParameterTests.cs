using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Generators.Contexts;

namespace Torpor.Generators.Tests.Contexts;

/// <summary>
/// What a query method's parameters and the columns they meet are read as (ADR-0023, Decision 4
/// and Amendment 3).
/// </summary>
public sealed class QueryControlParameterTests
{
    private const string Lines = "Torpor.Sessions.Associations.Association<Order> lines";

    [Test]
    public async Task ASignatureQueryFetchesItsAssociationParametersInOrder()
    {
        var members = $$"""
            public partial ValueTask<IList<Order>> WithPriority(int priority, {{Lines}}, Torpor.Sessions.Associations.Association<Order> events);
            """;

        var (source, output) = ContextHarness.RunOrderRepository(members);

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");

        await Assert
            .That(ContextHarness.ImplementationOf(source, "WithPriority"))
            .Contains(".Priority.Eq(@priority)).Fetch(@lines).Fetch(@events).ListAsync();");
    }

    [Test]
    [Arguments(
        "public partial ValueTask<long> Count(Torpor.Sessions.Associations.Association<Order> lines);",
        "parameter 'lines' fetches an association, which a count or exists query does not load; remove it"
    )]
    [Arguments(
        "public partial ValueTask<bool> Any(Torpor.Sessions.Associations.Association<Order> lines);",
        "parameter 'lines' fetches an association, which a count or exists query does not load; remove it"
    )]
    [Arguments(
        "public partial ValueTask<IList<Order>> All(Torpor.Sessions.Associations.Association<Customer> other);",
        "parameter 'other' fetches an association of 'Customer', but the query reads 'Order'; take an Association<Order>"
    )]
    [Arguments(
        "public partial ValueTask<IList<Order>> All(Torpor.Sessions.Associations.Association<Order>? lines);",
        "parameter 'lines' is a nullable association, and a query fetches each one it is given; declare it without '?'"
    )]
    [Arguments(
        """[Sql("SELECT {o.*} FROM {Order o}")] public partial ValueTask<IList<Order>> All(Torpor.Sessions.Associations.Association<Order> lines);""",
        "parameter 'lines' is an association, which [Sql] does not fetch; fetch it in a signature or [Query] query"
    )]
    public async Task AnAssociationThatCannotBeFetchedIsTorp0077(string members, string reason)
    {
        var diagnostics = ContextHarness.Reported(
            ContextSources.TradingSession,
            ContextSources.OrderRepositoryPart(members)
        );

        var diagnostic = diagnostics.Single(found =>
            found.Id.StartsWith("TORP", System.StringComparison.Ordinal)
        );

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0077");

        await Assert
            .That(diagnostic.GetMessage(CultureInfo.InvariantCulture))
            .Contains(": " + reason + ";");
    }

    [Test]
    public async Task AColumnSaysWhetherItMayHoldNullAndWhetherItIsAnEnum()
    {
        var (run, _) = ContextHarness.Run(ContextSources.TradingSession);

        var order = run
            .Results.Single()
            .TrackedSteps[ContextPipeline.SelectStep]
            .SelectMany(step => step.Outputs)
            .Select(output => output.Value)
            .OfType<ContextSelection>()
            .Single()
            .Aggregates.Select(aggregate => aggregate.Entity!)
            .Single(entity => entity.Name == "Order");

        await Assert
            .That(
                string.Join(
                    " ",
                    order.Columns.Where(column => column.IsNullable).Select(column => column.Name)
                )
            )
            .IsEqualTo("Notes CustomerId");

        await Assert
            .That(
                order.Columns.Where(column => column.IsEnum).Select(column => column.Name).Single()
            )
            .IsEqualTo("Status");
    }
}
