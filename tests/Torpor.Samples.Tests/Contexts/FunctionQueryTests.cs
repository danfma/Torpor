using System.Linq;
using System.Threading.Tasks;
using Ordering.Domain.Customers;
using Ordering.Persistence;
using Ordering.Persistence.Customers;
using Torpor.Samples.Tests.Sessions;
using Torpor.Sessions.Queries.Criteria;

namespace Torpor.Samples.Tests.Contexts;

/// <summary>A function of a <c>[Query]</c> over the fake database (ADR-0023, Decision 9).</summary>
public sealed class FunctionQueryTests
{
    [Test]
    public async Task TheSampleLookupSendsTheStatementOfItsCriteriaWithTheNameInLowerCase()
    {
        var generated = await Sent(context => context.Customers.Named("ADA").AsTask());

        var written = await Sent(context =>
            context
                .Session.Query<Customer>()
                .Where(Functions.Lower(CustomerColumns.Name).Eq("ada"))
                .OrderBy(CustomerColumns.Id)
                .ListAsync()
                .AsTask()
        );

        await Assert.That(generated).IsEqualTo(written);
        await Assert.That(generated.Sql).Contains("(lower(\"name\")) = $1");
    }

    private static async Task<(string Sql, string Parameters)> Sent(
        System.Func<OrderingSession, Task> run
    )
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsNoRow(["id", "name", "xmin"]);
        await run(new OrderingSession(session));

        var command = scenario.Database.Commands.Single();

        return (command.Sql, command.ParameterText);
    }
}
