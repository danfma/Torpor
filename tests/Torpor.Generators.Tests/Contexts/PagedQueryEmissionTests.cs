using System.Threading.Tasks;

namespace Torpor.Generators.Tests.Contexts;

/// <summary>
/// The criteria calls a <c>Page</c> parameter becomes in signature and <c>[Query]</c> methods
/// (ADR-0023, Amendment 5).
/// </summary>
public sealed class PagedQueryEmissionTests
{
    private const string Page = "Torpor.Sessions.Queries.Page";

    private const string Priority = "global::Shop.Persistence.OrderColumns.Priority";

    [Test]
    public async Task APageOfASignatureQueryIsSkipAndTakeAfterTheFilters()
    {
        var implementation = Implementation(
            $"public partial ValueTask<IList<Order>> Find(int priority, {Page} page, CancellationToken cancellationToken);"
        );

        await Assert
            .That(implementation)
            .Contains(
                $".Where({Priority}.Eq(@priority)).Skip(@page.Skip).Take(@page.Take).ListAsync(@cancellationToken);"
            );
    }

    /// <summary>The parameter is recognized by its type, in any position and under any name.</summary>
    [Test]
    public async Task APageIsRecognizedByItsTypeWhateverItsName()
    {
        var implementation = Implementation(
            $"public partial ValueTask<IList<Order>> Find({Page} priority);"
        );

        await Assert
            .That(implementation)
            .Contains(".Skip(@priority.Skip).Take(@priority.Take).ListAsync();");

        await Assert.That(implementation).DoesNotContain(".Where(");
    }

    [Test]
    public async Task APageOfAQueryFollowsItsOrderingsAndKeepsItsFetch()
    {
        var implementation = Implementation(
            $$"""
            [Query("from o in Orders where o.Priority > minimum orderby o.Priority, o.Id select o")]
            public partial ValueTask<IList<Order>> Find(int minimum, {{Page}} page, Torpor.Sessions.Associations.Association<Order> lines);
            """
        );

        await Assert
            .That(implementation)
            .Contains(
                $".OrderBy({Priority}).OrderBy(global::Shop.Persistence.OrderColumns.Id).Fetch(@lines).Skip(@page.Skip).Take(@page.Take).ListAsync();"
            );
    }

    /// <summary>A type of the user's own that is named <c>Page</c> is a value, not a page.</summary>
    [Test]
    public async Task AnotherTypeNamedPageIsNotAControlParameter()
    {
        var diagnostics = ContextHarness.Reported(
            ContextSources.TradingSession,
            ContextSources.OrderRepositoryPart(
                """
                public sealed class Page;

                public partial ValueTask<IList<Order>> Find(Page priority);
                """
            )
        );

        await Assert.That(diagnostics).Contains(found => found.Id == "TORP0081");
    }

    private static string Implementation(string members)
    {
        var (source, output) = ContextHarness.RunOrderRepository(members);

        var errors = ContextHarness.ErrorsOf(output);

        return errors.Length == 0 ? ContextHarness.ImplementationOf(source, "Find") : errors;
    }
}
