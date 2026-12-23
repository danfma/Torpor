using System;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Contexts;

namespace Torpor.Generators.Tests.Contexts;

/// <summary>What the functions of <c>[Query]</c> refuse (ADR-0023, Decisions 9 and 13).</summary>
public sealed class TextQueryFunctionDiagnosticTests
{
    private const string Known = "lower, upper, trim, length, coalesce, starts_with, like";

    [Test]
    [Arguments(
        "soundex(o.Notes) == p",
        "TORP0093",
        "Query: 'soundex' is not a known SQL function; known: "
            + Known
            + "; declare others with [SqlFunction] on the context, or use [Sql]"
    )]
    [Arguments(
        "lower(o.Notes, p) == p",
        "TORP0094",
        "Query: 'lower' takes 1 argument(s) (string), but 2 were given"
    )]
    [Arguments(
        "lower(o.Priority) == p",
        "TORP0094",
        "Query: argument 1 of 'lower' is 'int', but it takes 'string'"
    )]
    [Arguments(
        "o.Number.ToLower() == p",
        "TORP0094",
        "Query: argument 1 of 'ToLower' is 'Shop.OrderNumber', but it takes 'string'"
    )]
    [Arguments(
        "o.Notes.StartsWith(3)",
        "TORP0094",
        "Query: argument 2 of 'StartsWith' is 'int', but it takes 'string'"
    )]
    [Arguments(
        "(o.Priority ?? o.Priority) == p",
        "TORP0094",
        "Query: argument 1 of '??' is 'int', but it takes 'string'"
    )]
    public async Task AFunctionThatCannotBeCalled(string condition, string id, string message)
    {
        var diagnostic = Refusal(condition, "string p");

        await Assert.That(diagnostic.Id).IsEqualTo(id);
        await Assert.That(diagnostic.Message).IsEqualTo(message);
    }

    [Test]
    public async Task AWholeLiteralThatDoesNotFitItsParameterIsRefused()
    {
        var diagnostic = Refusal(
            "narrow(o.Notes, 40000) == 1",
            "",
            """
            [SqlFunction("narrow", typeof(int), typeof(string), typeof(short))]
            public sealed partial class TradingSession;
            """
        );

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0094");
    }

    [Test]
    public async Task AnUnknownNameListsTheDeclaredOnesToo()
    {
        var diagnostic = Refusal(
            "ext.other(o.Notes) == p",
            "string p",
            """
            [SqlFunction("ext.unaccent", typeof(string), typeof(string))]
            public sealed partial class TradingSession;
            """
        );

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0093");

        await Assert
            .That(diagnostic.Message)
            .Contains($"known: {Known}, ext.unaccent (declared); ");
    }

    [Test]
    [Arguments("length(o.Notes) == p", "'length(o.Notes)' compares with 'int'")]
    [Arguments("lower(o.Notes) == n", "'lower(o.Notes)' compares with 'string'")]
    public async Task AResultNamesTheCallAParameterDoesNotCompareWith(
        string condition,
        string expected
    )
    {
        var diagnostic = Refusal(condition, "string p, int n");

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0081");
        await Assert.That(diagnostic.Message).Contains(expected);
    }

    [Test]
    [Arguments("o.Notes.ToLower(p) == p")]
    [Arguments("o.Notes.ToLowerInvariant() == p")]
    [Arguments("o.Notes.StartsWith(p, comparison)")]
    [Arguments("lower(o.Notes) == lower(p)")]
    [Arguments("lower(o.Notes) == o.Notes")]
    [Arguments("lower(p) == p")]
    [Arguments("coalesce(p, o.Notes) == p")]
    [Arguments("starts_with(o.Notes, p) == true")]
    [Arguments("lower(null) == p")]
    [Arguments("lower(o.Notes)")]
    [Arguments("p.Trim() == o.Notes")]
    public async Task AnUnsupportedCallListsBothLayers(string condition)
    {
        var diagnostic = Refusal(condition, "string p, int comparison");

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0092");

        await Assert
            .That(diagnostic.Message)
            .Contains("lower, upper, trim, length, coalesce, starts_with, like")
            .And.Contains("ToLower")
            .And.Contains("[Sql]");
    }

    [Test]
    [Arguments(
        """("a b", typeof(string))""",
        "a b",
        "the name is not an identifier or schema.identifier"
    )]
    [Arguments(
        """("a.b.c", typeof(string))""",
        "a.b.c",
        "the name is not an identifier or schema.identifier"
    )]
    [Arguments(
        """("lower", typeof(string), typeof(string))""",
        "lower",
        "it hides the built-in 'lower'"
    )]
    [Arguments("""("f", typeof(object))""", "f", "'object' is not a type [Query] can check")]
    [Arguments(
        """("f", typeof(string), typeof(int?))""",
        "f",
        "'int?' is not a type [Query] can check"
    )]
    [Arguments(
        """("f", typeof(Shop.OrderNumber))""",
        "f",
        "'Shop.OrderNumber' is not a type [Query] can check"
    )]
    public async Task ADeclarationThatCannotBeUsed(string arguments, string name, string reason)
    {
        var diagnostic = Single(
            ContextSources.PersistenceFile(
                $"""
                [SqlFunction{arguments}]
                public sealed partial class TradingSession;
                """
            )
        );

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0095");

        await Assert
            .That(diagnostic.Message)
            .IsEqualTo($"[SqlFunction(\"{name}\")] on 'TradingSession' cannot be used: {reason}");
    }

    [Test]
    public async Task ADeclarationRepeatedWithTheSameArityIsRefusedOnce()
    {
        var diagnostic = Single(
            ContextSources.PersistenceFile(
                """
                [SqlFunction("f", typeof(string), typeof(string))]
                [SqlFunction("f", typeof(int), typeof(int))]
                [SqlFunction("f", typeof(int))]
                public sealed partial class TradingSession;
                """
            )
        );

        await Assert.That(diagnostic.Message).EndsWith("it is declared twice with 1 argument(s)");
    }

    /// <summary>The markers are there to be read by C# and by an editor, so they match the table.</summary>
    [Test]
    public async Task TheMarkerMethodsAreTheBuiltInNames()
    {
        var markers = typeof(QueryFunctions)
            .GetMethods()
            .Where(method => method.DeclaringType == typeof(QueryFunctions))
            .Select(method => $"{method.Name}/{method.GetParameters().Length}");

        await Assert
            .That(string.Join(" ", markers))
            .IsEqualTo(
                string.Join(
                    " ",
                    Torpor.Generators.Contexts.Queries.Translation.FunctionTable.SqlStyle.Select(
                        function => $"{function.Name}/{function.Parameters.Count}"
                    )
                )
            );
    }

    [Test]
    public async Task AQueryTextWithTheSqlStyleNamesCompilesAsCSharp()
    {
        var (_, output) = ContextHarness.Run(
            ContextSources.TradingSession,
            """
            using System.Linq;
            using static Torpor.Contexts.QueryFunctions;

            internal static class Pasted
            {
                public static IQueryable<Row> Of(IQueryable<Row> Orders, string p, int n) =>
                    from o in Orders
                    where lower(o.Notes) == p && upper(o.Notes) == trim(p) && length(o.Notes) > n
                        && coalesce(o.Notes, "") != p && starts_with(o.Notes, p) && like(o.Notes, p)
                    select o;

                public sealed class Row
                {
                    public string? Notes { get; set; }
                }
            }
            """
        );

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    private static (string Id, string Message) Refusal(
        string condition,
        string parameters,
        string? declarations = null
    )
    {
        var members =
            $"[Query(\"from o in Orders where {condition} select o\")] public partial ValueTask<IList<Order>> Find({parameters});";

        return declarations is null
            ? Single(ContextSources.OrderRepositoryPart(members))
            : Single(
                ContextSources.OrderRepositoryPart(members),
                ContextSources.PersistenceFile(declarations)
            );
    }

    private static (string Id, string Message) Single(params string[] sources)
    {
        var diagnostic = ContextHarness
            .Reported([ContextSources.TradingSession, .. sources])
            .Single(found =>
                found.Id.StartsWith("TORP", StringComparison.Ordinal) && found.Id != "TORP0087"
            );

        return (
            diagnostic.Id,
            diagnostic.GetMessage(System.Globalization.CultureInfo.InvariantCulture)
        );
    }
}
