using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Tests.Contexts;

/// <summary>
/// The names <c>Property</c> and <c>Repository</c> give to an aggregate's members (ADR-0023,
/// Decisions 2 and 3): a text that cannot name a member is refused on its attribute (TORP0096)
/// with nothing generated for that aggregate, and two aggregates that would declare one member, or
/// that are one entity, are refused on the second (TORP0074).
/// </summary>
public sealed class AggregateNamingTests
{
    [Test]
    [Arguments("""Property = "" """, "Property", "", "repository property", "Customers")]
    [Arguments("""Property = " " """, "Property", " ", "repository property", "Customers")]
    [Arguments("""Property = "1st" """, "Property", "1st", "repository property", "Customers")]
    [Arguments("""Repository = "" """, "Repository", "", "repository class", "CustomerRepository")]
    [Arguments(
        """Repository = "Customer Repository" """,
        "Repository",
        "Customer Repository",
        "repository class",
        "CustomerRepository"
    )]
    public async Task ANameThatIsNotAnIdentifierIsRefusedOnItsAttribute(
        string argument,
        string named,
        string value,
        string member,
        string fallback
    )
    {
        var source = LedgerOf(
            $"[Aggregate(typeof(Order))]\n[Aggregate(typeof(Customer), {argument})]"
        );

        var (run, output) = ContextHarness.Run(source);
        var diagnostic = ContextHarness.Reported(source).Single();
        var generated = ContextHarness.ContextSourceOf(run, "Ledger");

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0096");
        await Assert.That(diagnostic.Severity).IsEqualTo(DiagnosticSeverity.Error);

        await Assert
            .That(diagnostic.GetMessage(CultureInfo.InvariantCulture))
            .IsEqualTo(
                $"{named} = \"{value}\" cannot name the {member} of 'Customer' in 'Ledger': it is not a C# identifier; remove it to get '{fallback}', or choose another name"
            );

        await Assert
            .That(ContextHarness.TextAt(diagnostic, source))
            .StartsWith("Aggregate(typeof(Customer), ");

        await Assert.That(generated).Contains("class OrderRepository");
        await Assert.That(generated).DoesNotContain("global::Shop.Customer");
        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    [Arguments(
        """Property = "Session" """,
        "a session context already has a member named 'Session'"
    )]
    [Arguments(
        """Property = "FlushAsync" """,
        "a session context already has a member named 'FlushAsync'"
    )]
    [Arguments(
        """Repository = "BeginTransaction" """,
        "a session context already has a member named 'BeginTransaction'"
    )]
    [Arguments("""Property = "Ledger" """, "it is the name of the context")]
    [Arguments("""Repository = "Ledger" """, "it is the name of the context")]
    [Arguments(
        """Property = "CustomerRepository" """,
        "it is also the name of the repository class of this aggregate"
    )]
    [Arguments(
        """Property = "Buyers", Repository = "Buyers" """,
        "it is also the name of the repository class of this aggregate"
    )]
    [Arguments(
        """Repository = "Customers" """,
        "it is also the name of the repository property of this aggregate"
    )]
    public async Task ANameTheContextCannotDeclareIsRefusedOnItsAttribute(
        string argument,
        string reason
    )
    {
        var source = LedgerOf($"[Aggregate(typeof(Customer), {argument})]");

        var (run, output) = ContextHarness.Run(source);
        var diagnostic = ContextHarness.Reported(source).Single();

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0096");

        await Assert
            .That(diagnostic.GetMessage(CultureInfo.InvariantCulture))
            .Contains($": {reason}; remove it to get '");

        await Assert
            .That(ContextHarness.ContextSourceOf(run, "Ledger"))
            .DoesNotContain("global::Shop.Customer");

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    [Arguments(
        "[Aggregate(typeof(Order))]\npublic sealed partial class Orders;",
        "The default name 'Orders' cannot name the repository property of 'Order' in 'Orders': it is the name of the context; set Property = \"…\" on its [Aggregate]"
    )]
    [Arguments(
        "[Aggregate(typeof(Order))]\npublic sealed partial class OrderRepository;",
        "The default name 'OrderRepository' cannot name the repository class of 'Order' in 'OrderRepository': it is the name of the context; set Repository = \"…\" on its [Aggregate]"
    )]
    public async Task ADefaultNameTheContextCannotDeclareIsRefusedOnItsAttribute(
        string declaration,
        string message
    )
    {
        var source = ContextSources.PersistenceFile(declaration);

        var (_, output) = ContextHarness.Run(source);
        var diagnostic = ContextHarness.Reported(source).Single();

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0096");
        await Assert.That(diagnostic.GetMessage(CultureInfo.InvariantCulture)).IsEqualTo(message);

        await Assert
            .That(ContextHarness.TextAt(diagnostic, source))
            .IsEqualTo("Aggregate(typeof(Order))");

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    public async Task ADefaultNameThatIsAMemberOfEveryContextIsRefused()
    {
        var source = ContextSources.PersistenceFile(
            """
            internal sealed class Equal
            {
                private int _id;
            }

            internal sealed class EqualMapping : Torpor.Mapping.ClassMapping<Equal>
            {
                public EqualMapping()
                {
                    Table("equals");
                    Id<int>("_id");
                }
            }

            [Aggregate(typeof(Equal))]
            internal sealed partial class Ledger;
            """
        );

        var (_, output) = ContextHarness.Run(source);
        var diagnostic = ContextHarness.Reported(source).Single();

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0096");

        await Assert
            .That(diagnostic.GetMessage(CultureInfo.InvariantCulture))
            .IsEqualTo(
                "The default name 'Equals' cannot name the repository property of 'Equal' in 'Ledger': a session context already has a member named 'Equals'; set Property = \"…\" on its [Aggregate]"
            );

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    public async Task ANameThatIsAKeywordIsWrittenEscaped()
    {
        var source = LedgerOf(
            """[Aggregate(typeof(Customer), Property = "class", Repository = "namespace")]"""
        );

        var (run, output) = ContextHarness.Run(source);
        var generated = ContextHarness.ContextSourceOf(run, "Ledger");

        await Assert.That(ContextHarness.Reported(source)).IsEmpty();

        await Assert
            .That(generated)
            .Contains("public @namespace @class => this._class ??= new @namespace(base.Session);");

        await Assert.That(generated).Contains("public sealed partial class @namespace");
        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    [Arguments("record")]
    [Arguments("var")]
    [Arguments("await")]
    [Arguments("partial")]
    public async Task ANameThatIsAKeywordInSomePlacesIsWrittenEscapedToo(string name)
    {
        var source = LedgerOf(
            $"""[Aggregate(typeof(Customer), Property = "{name}s", Repository = "{name}")]"""
        );

        var (run, output) = ContextHarness.Run(source);

        await Assert.That(ContextHarness.Reported(source)).IsEmpty();

        await Assert
            .That(ContextHarness.ContextSourceOf(run, "Ledger"))
            .Contains($"public sealed partial class @{name}");

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    [Arguments("""Property = "Items" """, """Property = "items" """, "_items")]
    [Arguments("", """Property = "_orders" """, "_orders")]
    public async Task TwoAggregatesWhoseRepositoriesWouldBeKeptInOneFieldAreRefused(
        string first,
        string second,
        string field
    )
    {
        var source = LedgerOf(
            $"""
            [Aggregate(typeof(Order){(first.Length == 0 ? "" : ", " + first)})]
            [Aggregate(typeof(Customer), {second})]
            """
        );

        var (_, output) = ContextHarness.Run(source);
        var diagnostic = ContextHarness.Reported(source).Single();

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0074");

        await Assert
            .That(diagnostic.GetMessage(CultureInfo.InvariantCulture))
            .StartsWith(
                $"Aggregates 'Order' and 'Customer' of 'Ledger' both produce the member '{field}'; "
            );

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    public async Task APropertyNamedAsTheRepositoryClassOfAnotherAggregateIsRefused()
    {
        var source = LedgerOf(
            """
            [Aggregate(typeof(Order))]
            [Aggregate(typeof(Customer), Property = "OrderRepository")]
            """
        );

        var (_, output) = ContextHarness.Run(source);
        var diagnostic = ContextHarness.Reported(source).Single();

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0074");

        await Assert
            .That(diagnostic.GetMessage(CultureInfo.InvariantCulture))
            .StartsWith(
                "Aggregates 'Order' and 'Customer' of 'Ledger' both produce the member 'OrderRepository'; "
            );

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    [Arguments("""Property = "Others" """, "both produce the member 'OrderRepository'")]
    [Arguments("""Property = "Others", Repository = "OtherRepository" """, "are the same entity")]
    public async Task AnEntityListedTwiceUnderOtherNamesIsStillRefused(
        string argument,
        string reason
    )
    {
        var source = LedgerOf(
            $"""
            [Aggregate(typeof(Order))]
            [Aggregate(typeof(Order), {argument})]
            """
        );

        var (run, output) = ContextHarness.Run(source);
        var diagnostic = ContextHarness.Reported(source).Single();

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0074");

        await Assert
            .That(diagnostic.GetMessage(CultureInfo.InvariantCulture))
            .IsEqualTo(
                $"Aggregates 'Order' and 'Order' of 'Ledger' {reason}; list each entity once, and set Property = \"…\" or Repository = \"…\" on one [Aggregate] when two entities share a name"
            );

        await Assert
            .That(ContextHarness.TextAt(diagnostic, source))
            .StartsWith("Aggregate(typeof(Order), ");

        await Assert.That(ContextHarness.ContextSourceOf(run, "Ledger")).DoesNotContain("Others");
        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    private static string LedgerOf(string attributes) =>
        ContextSources.PersistenceFile($"{attributes}\npublic sealed partial class Ledger;");
}
