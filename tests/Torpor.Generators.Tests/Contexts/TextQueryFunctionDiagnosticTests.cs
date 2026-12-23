using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Torpor.Contexts;
using Torpor.Generators.Contexts.Queries.Language;
using Torpor.Sql.Syntax;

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

    /// <summary>The arguments after a refused one are used too: the text names them.</summary>
    [Test]
    public async Task ARefusedArgumentIsTheOnlyFinding()
    {
        var diagnostic = Refusal("starts_with(coalesce(o.Notes, q), p)", "string? q, string p");

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0081");
    }

    /// <summary>The other side of a comparison is used too, when the side with no row is refused.</summary>
    [Test]
    [Arguments("lower(q) == coalesce(o.Notes, p)", "TORP0081")]
    [Arguments("lower(missing) == coalesce(o.Notes, p)", "TORP0091")]
    public async Task ARefusedSideIsTheOnlyFinding(string condition, string id)
    {
        var diagnostic = Refusal(condition, "string? q, string p");

        await Assert.That(diagnostic.Id).IsEqualTo(id);
    }

    [Test]
    [Arguments("starts_with(p, q)")]
    [Arguments("flag()")]
    public async Task AConditionThatReadsNoMemberIsRefused(string condition)
    {
        var diagnostic = Refusal(
            condition,
            "string p, string q",
            """
            [SqlFunction("flag", typeof(bool))]
            public sealed partial class TradingSession;
            """
        );

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0092");
        await Assert.That(diagnostic.Message).Contains("reads no member");
    }

    [Test]
    public async Task ANameDeclaredTwiceListsEachOfItsArities()
    {
        var diagnostic = Refusal(
            "pick(o.Notes, p, p) == p",
            "string p",
            """
            [SqlFunction("pick", typeof(string), typeof(string))]
            [SqlFunction("pick", typeof(string), typeof(string), typeof(string))]
            public sealed partial class TradingSession;
            """
        );

        await Assert
            .That(diagnostic.Message)
            .IsEqualTo(
                "Query: 'pick' takes 1 argument(s) (string) or 2 argument(s) (string, string), but 3 were given"
            );
    }

    [Test]
    public async Task ANullableFallbackIsToldItIsAnArgument()
    {
        var diagnostic = Refusal("coalesce(o.Notes, q) == p", "string? q, string p");

        await Assert.That(diagnostic.Message).Contains("cannot be given to a function");
    }

    [Test]
    public async Task ANullListOfArgumentTypesIsAnEmptyOne()
    {
        var diagnostic = Refusal(
            "noargs(o.Notes) == p",
            "string p",
            """
            [SqlFunction("noargs", typeof(string), null)]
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
    [Arguments(
        """("ext.Contains", typeof(bool), typeof(string))""",
        "ext.Contains",
        "a call of 'Contains' with one argument is read as a test of a collection's element"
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
    [Arguments("""("f", typeof(object))""", "f(o.Notes) == p")]
    [Arguments("""("f", typeof(string), typeof(int?))""", "f(o.Priority) == p")]
    [Arguments("""("f", typeof(Shop.OrderNumber))""", "f() == p")]
    [Arguments("""("ext.f", typeof(string), typeof(object))""", "ext.f(o.Notes) == p")]
    [Arguments(
        """("lower", typeof(string), typeof(string), typeof(string))""",
        "lower(o.Notes, p) == p"
    )]
    [Arguments("""("f", typeof(bool), typeof(object))""", "f(o.Notes)")]
    [Arguments("""("f", typeof(string), typeof(object))""", "lower(f(o.Notes)) == p")]
    public async Task ACallOfARefusedDeclarationReportsTheDeclarationOnly(
        string arguments,
        string condition
    )
    {
        var diagnostic = Single(
            ContextSources.OrderRepositoryPart(
                $"[Query(\"from o in Orders where {condition} select o\")] public partial ValueTask<IList<Order>> Find(string p);"
            ),
            ContextSources.PersistenceFile(
                $"""
                [SqlFunction{arguments}]
                public sealed partial class TradingSession;
                """
            )
        );

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0095");
    }

    /// <summary>
    /// The binder stops at the first mistake that stops it. One ahead of the refused call is
    /// reported with the declaration; one behind it is not reached.
    /// </summary>
    [Test]
    [Arguments("o.Missing == p && bad(o.Notes) == p", "TORP0085 TORP0095")]
    [Arguments("bad(o.Notes) == p && o.Missing == p", "TORP0095")]
    [Arguments("bad(o.Notes) == o.Notes && o.Notes == p", "TORP0092 TORP0095")]
    public async Task AMistakeAheadOfTheRefusedCallIsReportedToo(string condition, string ids)
    {
        var diagnostics = ContextHarness.Reported(
            ContextSources.TradingSession,
            ContextSources.OrderRepositoryPart(
                $"[Query(\"from o in Orders where {condition} select o\")] public partial ValueTask<IList<Order>> Find(string p);"
            ),
            ContextSources.PersistenceFile(
                """
                [SqlFunction("bad", typeof(object))]
                public sealed partial class TradingSession;
                """
            )
        );

        await Assert
            .That(string.Join(" ", diagnostics.Select(found => found.Id).Order()))
            .IsEqualTo(ids);
    }

    /// <summary>A call the accepted signature cannot take may be meant for the refused one.</summary>
    [Test]
    [Arguments(
        """[SqlFunction("f", typeof(string), typeof(int))]""",
        """[SqlFunction("f", typeof(string), typeof(string))]""",
        "f(o.Notes) == p"
    )]
    [Arguments(
        """[SqlFunction("f", typeof(string), typeof(int))]""",
        """[SqlFunction("f", typeof(string), typeof(object))]""",
        "f(p) == p"
    )]
    [Arguments(
        """[SqlFunction("f", typeof(string), typeof(int), typeof(int))]""",
        """[SqlFunction("f", typeof(string), typeof(int), typeof(object))]""",
        "f(o.Priority, p) == p"
    )]
    [Arguments(
        """[SqlFunction("length", typeof(int), typeof(int))]""",
        "",
        "length(o.Priority) == 1 && o.Notes == p"
    )]
    [Arguments(
        """[SqlFunction("coalesce", typeof(string), typeof(string), typeof(int))]""",
        "",
        "coalesce(o.Notes, 1) == p"
    )]
    [Arguments(
        """[SqlFunction("f", typeof(string), typeof(bool))]""",
        """[SqlFunction("f", typeof(string), typeof(object))]""",
        "f(1) == p"
    )]
    [Arguments(
        """[SqlFunction("f", typeof(string), typeof(string))]""",
        """[SqlFunction("f", typeof(string), typeof(Shop.OrderStatus))]""",
        "f(OrderStatus.Draft) == p"
    )]
    [Arguments(
        """[SqlFunction("f", typeof(int), typeof(string))]""",
        """[SqlFunction("f", typeof(string), typeof(string))]""",
        "f(o.Notes) == p"
    )]
    [Arguments(
        """[SqlFunction("f", typeof(int), typeof(string))]""",
        """[SqlFunction("f", typeof(bool), typeof(string))]""",
        "f(o.Notes)"
    )]
    [Arguments(
        """[SqlFunction("f", typeof(int), typeof(string))]""",
        """[SqlFunction("f", typeof(string), typeof(string))]""",
        "lower(f(o.Notes)) == p"
    )]
    public async Task ACallThatMayMeanARefusedTwinReportsTheDeclarationOnly(
        string first,
        string second,
        string condition
    )
    {
        var diagnostic = Single(
            ContextSources.OrderRepositoryPart(
                $"[Query(\"from o in Orders where {condition} select o\")] public partial ValueTask<IList<Order>> Find(string p);"
            ),
            ContextSources.PersistenceFile(
                $"""
                {first}
                {second}
                public sealed partial class TradingSession;
                """
            )
        );

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0095");
    }

    /// <summary>A null compiles, so it is refused here rather than dropped.</summary>
    [Test]
    [Arguments("""(null!, typeof(string))""", "")]
    [Arguments("""("f", null!)""", "f")]
    [Arguments("""("f", typeof(string), new System.Type[] { null! })""", "f")]
    public async Task ADeclarationWithANullIsRefused(string arguments, string name)
    {
        var diagnostic = Single(
            ContextSources.OrderRepositoryPart(
                """[Query("from o in Orders where o.Notes == p select o")] public partial ValueTask<IList<Order>> Find(string p);"""
            ),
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
            .IsEqualTo(
                $"[SqlFunction(\"{name}\")] on 'TradingSession' cannot be used: the name, the result type and each argument type must not be null"
            );
    }

    /// <summary>Only the refused arity is silent: the accepted one is still checked.</summary>
    [Test]
    public async Task ACallOfTheAcceptedArityOfARefusedNameIsStillChecked()
    {
        var diagnostics = ContextHarness.Reported(
            ContextSources.TradingSession,
            ContextSources.OrderRepositoryPart(
                """[Query("from o in Orders where f(o.Priority) == p select o")] public partial ValueTask<IList<Order>> Find(string p);"""
            ),
            ContextSources.PersistenceFile(
                """
                [SqlFunction("f", typeof(string), typeof(string))]
                [SqlFunction("f", typeof(string), typeof(object), typeof(object))]
                public sealed partial class TradingSession;
                """
            )
        );

        await Assert
            .That(string.Join(" ", diagnostics.Select(found => found.Id).Order()))
            .IsEqualTo("TORP0094 TORP0095");
    }

    /// <summary>The refused query still has a body, so C# reports no missing implementation.</summary>
    [Test]
    public async Task AQueryOfARefusedDeclarationIsGivenAThrowingBody()
    {
        var (run, output) = ContextHarness.Run(
            ContextSources.TradingSession,
            ContextSources.OrderRepositoryPart(
                """[Query("from o in Orders where f(o.Notes) == p select o")] public partial ValueTask<IList<Order>> Find(string p);"""
            ),
            ContextSources.PersistenceFile(
                """
                [SqlFunction("f", typeof(string), typeof(object))]
                public sealed partial class TradingSession;
                """
            )
        );

        var source = ContextHarness.ContextSourceOf(run, "TradingSession");

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");

        await Assert
            .That(ContextHarness.ImplementationOf(source, "Find"))
            .Contains("has a Torpor build error");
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

    [Test]
    public async Task TheUnsupportedMessageNamesEveryFunctionOfTheTable()
    {
        var message =
            Torpor.Generators.Contexts.ContextDiagnostics.UnsupportedInQuery.MessageFormat.ToString(
                System.Globalization.CultureInfo.InvariantCulture
            );

        // values.Contains is a test of a collection, not the member of a string.
        const string collectionTest = "values.Contains(o.Member)";

        await Assert.That(message).Contains(collectionTest);

        var listed = message.Replace(collectionTest, "");

        var missing = FunctionTable
            .SqlStyle.Concat(FunctionTable.Members)
            .Append(FunctionTable.Coalescing)
            .Select(function => function.Name)
            .Where(name => !Regex.IsMatch(listed, $@"(?<!\w){Regex.Escape(name)}(?!\w)"));

        await Assert.That(string.Join(" ", missing)).IsEmpty();
    }

    /// <summary>The markers are there to be read by C# and by an editor, so they match the table.</summary>
    [Test]
    public async Task TheMarkerMethodsHaveTheSignaturesOfTheTable()
    {
        var markers = typeof(QueryFunctions)
            .GetMethods()
            .Where(method => method.DeclaringType == typeof(QueryFunctions))
            .Select(method =>
                $"{method.Name}({string.Join(", ", method.GetParameters().Select(parameter => Keyword(parameter.ParameterType)))}) {Keyword(method.ReturnType)}"
            );

        var table = FunctionTable.SqlStyle.Select(function =>
            $"{function.Name}({string.Join(", ", function.Parameters)}) {function.Result}"
        );

        await Assert.That(string.Join("; ", markers)).IsEqualTo(string.Join("; ", table));
    }

    private static string Keyword(Type type) =>
        (Nullable.GetUnderlyingType(type) ?? type) switch
        {
            var value when value == typeof(string) => "string",
            var value when value == typeof(int) => "int",
            var value when value == typeof(bool) => "bool",
            { IsGenericParameter: true } => "T",
            var value => value.Name,
        };

    /// <summary>A declaration the build takes is one the runtime writes, and the reverse.</summary>
    [Test]
    [Arguments("name")]
    [Arguments("schema.name")]
    [Arguments("_n1")]
    [Arguments("ação")]
    [Arguments("1name")]
    [Arguments("a b")]
    [Arguments("a.b.c")]
    [Arguments("a.")]
    [Arguments("name()")]
    [Arguments("")]
    public async Task TheBuildAndTheRuntimeTakeTheSameNames(string name)
    {
        var refusedByTheBuild = ContextHarness
            .Reported(
                ContextSources.TradingSession,
                ContextSources.PersistenceFile(
                    $"[SqlFunction(\"{name}\", typeof(string))] public sealed partial class TradingSession;"
                )
            )
            .Any(found => found.Id == "TORP0095");

        var refusedAtRunTime = false;

        try
        {
            FunctionCall.Declared(name);
        }
        catch (ArgumentException)
        {
            refusedAtRunTime = true;
        }

        await Assert.That(refusedByTheBuild).IsEqualTo(refusedAtRunTime);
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
        // A parameter the condition does not name would be refused as unused.
        parameters = string.Join(
            ", ",
            parameters
                .Split(", ", StringSplitOptions.RemoveEmptyEntries)
                .Where(parameter =>
                    Regex.IsMatch(condition, $@"(?<![.\w]){parameter.Split(' ')[1]}\b")
                )
        );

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
            .Single(found => found.Id.StartsWith("TORP", StringComparison.Ordinal));

        return (
            diagnostic.Id,
            diagnostic.GetMessage(System.Globalization.CultureInfo.InvariantCulture)
        );
    }
}
