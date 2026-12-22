using System.Linq;
using System.Threading.Tasks;

namespace Torpor.Generators.Tests.Contexts;

/// <summary>The constants <c>[Query]</c> compares a member with (ADR-0023, Open question 6).</summary>
public sealed class TextQueryLiteralTests
{
    private const string Orders = "global::Shop.Persistence.OrderColumns";
    private const string Rows = "public partial ValueTask<IList<Order>> Find";

    [Test]
    [Arguments("o.Priority == 3", "Priority.Eq(3)")]
    [Arguments("3 < o.Priority", "Priority.Gt(3)")]
    [Arguments("o.Priority != -3", "Priority.Ne(-3)")]
    [Arguments("o.Priority == 0x1F", "Priority.Eq(0x1F)")]
    [Arguments("o.Quantity >= 1_000L", "Quantity.Ge(1_000L)")]
    [Arguments("o.Weight < 2.5m", "Weight.Lt(2.5m)")]
    [Arguments("o.Total.Amount > 100m", "TotalAmount.Gt(100m)")]
    [Arguments("o.Notes == \"a\\\\b\"", "Notes.Eq(\"a\\\\b\")")]
    [Arguments("o.Status == OrderStatus.Draft", "Status.Eq(global::Shop.OrderStatus.@Draft)")]
    [Arguments("Shop.OrderStatus.Draft != o.Status", "Status.Ne(global::Shop.OrderStatus.@Draft)")]
    public async Task AConstantIsWrittenIntoTheCall(string condition, string call)
    {
        var (source, output) = ContextHarness.RunOrderRepository(
            $"[Query(\"\"\"from o in Orders where {condition} select o\"\"\")] {Rows}();"
        );

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");

        await Assert
            .That(ContextHarness.ImplementationOf(source, "Find"))
            .Contains($".Where({Orders}.{call})");
    }

    [Test]
    [Arguments(
        "o.Status == OrderStatus.Nope",
        "Query: 'OrderStatus.Nope' is neither the range variable 'o' nor a parameter of 'Find'; 'Shop.OrderStatus' has the constants: "
    )]
    [Arguments(
        "o.Status == Draft",
        "Query: 'Draft' is neither the range variable 'o' nor a parameter of 'Find'; write 'OrderStatus.Draft' for the constant"
    )]
    public async Task AConstantThatIsNoneSaysWhatIsOne(string condition, string message)
    {
        var members = $"[Query(\"from o in Orders where {condition} select o\")] {Rows}();";
        var diagnostic = TextQueryLocations.Reported(members).Single();

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0091");
        await Assert.That(TextQueryLocations.MessageOf(diagnostic)).StartsWith(message);
    }

    [Test]
    public async Task AnEnumIsNotOrderedByAConstantEither()
    {
        var diagnostic = TextQueryLocations
            .Reported(
                $"[Query(\"from o in Orders where o.Status < OrderStatus.Draft select o\")] {Rows}();"
            )
            .Single();

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0092");
    }

    [Test]
    public async Task ANullableMemberUnequalToAConstantWarnsAsWithAParameter()
    {
        var diagnostic = TextQueryLocations
            .Reported(
                $"[Query(\"\"\"from o in Orders where o.Notes != \"x\" select o\"\"\")] {Rows}();"
            )
            .Single();

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0230");
    }
}
