using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Tests.Projections;

/// <summary>
/// The calls and types the generator cannot project (ADR-0006, Decision 7): each is a diagnostic
/// at the call, never a guess, and the call is left to the method that throws.
/// </summary>
public sealed class ProjectionDiagnosticTests
{
    /// <summary>Each unsupported use with the exact, sorted list of diagnostics it reports.</summary>
    public static IEnumerable<(string Ids, string Declarations, string Members)> Unsupported()
    {
        // TORP0044: the type argument is, or contains, a type parameter.
        yield return ("TORP0044", "", Generic("Transformers.AliasToBean<T>()"));
        yield return (
            "TORP0044",
            "public sealed class Envelope<T> { public T? Body { get; set; } }",
            Generic("Transformers.AliasToBean<Envelope<T>>()")
        );
        yield return ("TORP0044", "", Generic("Transformers.AliasToBean<T[]>()"));
        yield return (
            "TORP0044",
            "",
            Generic("Transformers.AliasToBean<System.Collections.Generic.List<T>>()")
        );

        // TORP0045: a reference that is not a call.
        yield return (
            "TORP0045",
            "public sealed class Tag { public string Name { get; set; } = \"\"; }",
            "public static Func<ResultTransformer<Tag>> Use() => Transformers.AliasToBean<Tag>;"
        );

        // TORP0046: a call the compiler cannot intercept, inside an expression tree.
        yield return (
            "TORP0046",
            "public sealed class Tag { public string Name { get; set; } = \"\"; }",
            "public static System.Linq.Expressions.Expression<Func<ResultTransformer<Tag>>> Use() => () => Transformers.AliasToBean<Tag>();"
        );

        yield return (
            "TORP0046",
            "public sealed class Tag { public string Name { get; set; } = \"\"; }",
            "public static object Use(System.Linq.IQueryable<int> numbers) => from number in numbers select Transformers.AliasToBean<Tag>();"
        );

        // TORP0047: the generated code, a file type elsewhere, cannot name the type.
        yield return (
            "TORP0047",
            "",
            "private sealed class Hidden { } public static object Use() => Transformers.AliasToBean<Hidden>();"
        );
        yield return (
            "TORP0047",
            "public class Holder { protected sealed class Inner { } public static object Use() => Transformers.AliasToBean<Inner>(); }",
            ""
        );
        yield return (
            "TORP0047",
            "file sealed class Local { }",
            "public static object Use() => Transformers.AliasToBean<Local>();"
        );
        yield return (
            "TORP0047",
            "public sealed class Page<T> { }",
            "private sealed class Hidden { } public static object Use() => Transformers.AliasToBean<Page<Hidden>>();"
        );

        // TORP0048: an abstract class.
        yield return (
            "TORP0048",
            "public abstract class Shape { }",
            "public static object Use() => Transformers.AliasToBean<Shape>();"
        );

        // TORP0049: no public constructor, as a domain entity with a private one.
        yield return (
            "TORP0049",
            "public sealed class Order { private Order() { } internal Order(int id) { } }",
            "public static object Use() => Transformers.AliasToBean<Order>();"
        );

        // TORP0050: a type that passes `where TResult : class` and is not a class.
        yield return (
            "TORP0050",
            "public interface ITag { }",
            "public static object Use() => Transformers.AliasToBean<ITag>();"
        );
        yield return (
            "TORP0050",
            "",
            "public static object Use() => Transformers.AliasToBean<Action>();"
        );
        yield return (
            "TORP0050",
            "",
            "public static object Use() => Transformers.AliasToBean<int[]>();"
        );
        yield return (
            "TORP0050",
            "",
            "public static object Use() => Transformers.AliasToBean<string>();"
        );
        yield return (
            "TORP0050",
            "",
            "public static object Use() => Transformers.AliasToBean<object>();"
        );

        // TORP0051: more than one candidate constructor.
        yield return (
            "TORP0051",
            "public sealed class Tag { public Tag() { } public Tag(string name) { } }",
            "public static object Use() => Transformers.AliasToBean<Tag>();"
        );

        // TORP0052: two members accept the same column name.
        yield return (
            "TORP0052",
            "public sealed class User { public int UserId { get; set; } public int UserID { get; set; } }",
            "public static object Use() => Transformers.AliasToBean<User>();"
        );
        yield return (
            "TORP0052",
            "public sealed class User { public User(int id, int ID) { } }",
            "public static object Use() => Transformers.AliasToBean<User>();"
        );
    }

    /// <summary>
    /// TORP0054: C# lets an internal class have required members that are not public, which the
    /// projection cannot initialize; without the diagnostic the generated code fails with CS9035.
    /// </summary>
    [Test]
    [Arguments("internal sealed class Tag { internal required string Name { get; set; } }")]
    [Arguments("internal sealed class Tag { public required string Name { get; internal set; } }")]
    [Arguments("internal sealed class Tag { internal required string Name = \"\"; }")]
    public async Task ARequiredMemberThatIsNotPublicIsReported(string declaration)
    {
        var (run, output) = ProjectionHarness.Run(
            Application(
                declaration,
                "internal static object Use() => Transformers.AliasToBean<Tag>();"
            )
        );

        await Assert.That(ProjectionHarness.ReportedIds(run)).IsEqualTo("TORP0054");
        await Assert.That(run.GeneratedTrees.Length).IsEqualTo(0);
        await Assert.That(ProjectionHarness.Problems(output)).IsEqualTo("");
    }

    [Test]
    public async Task AnInternalClassWithPublicRequiredMembersIsProjected()
    {
        var (run, output) = ProjectionHarness.Run(
            Application(
                "internal sealed class Tag { public required string Name { get; set; } public required int Size; }",
                "internal static object Use() => Transformers.AliasToBean<Tag>();"
            )
        );

        await Assert.That(ProjectionHarness.ReportedIds(run)).IsEqualTo("");
        await Assert.That(ProjectionHarness.Problems(output)).IsEqualTo("");
    }

    [Test]
    [MethodDataSource(nameof(Unsupported))]
    public async Task AnUnsupportedUseReportsItsDiagnosticAndIsNotIntercepted(
        string ids,
        string declarations,
        string members
    )
    {
        var (run, output) = ProjectionHarness.Run(Application(declarations, members));

        await Assert.That(ProjectionHarness.ReportedIds(run)).IsEqualTo(ids);
        await Assert.That(run.GeneratedTrees.Length).IsEqualTo(0);
        await Assert.That(ProjectionHarness.Problems(output)).IsEqualTo("");
    }

    [Test]
    public async Task TheDiagnosticSitsOnTheCallAndNamesTheWaysOut()
    {
        var (run, _) = ProjectionHarness.Run(
            Application("", Generic("Transformers.AliasToBean<T>()"))
        );

        var diagnostic = run.Diagnostics.Single();
        var text = diagnostic.Location.SourceTree!.ToString();

        await Assert.That(diagnostic.Severity).IsEqualTo(DiagnosticSeverity.Error);

        await Assert
            .That(
                text.Substring(
                    diagnostic.Location.SourceSpan.Start,
                    diagnostic.Location.SourceSpan.Length
                )
            )
            .IsEqualTo("AliasToBean<T>");

        await Assert
            .That(diagnostic.GetMessage(System.Globalization.CultureInfo.InvariantCulture))
            .IsEqualTo(
                "Transformers.AliasToBean<T>() cannot be replaced at build time because 'T' is not a concrete type here; "
                    + "call AliasToBean<T>() where T is a concrete class and pass the ResultTransformer<T> down, "
                    + "or implement IProjection<T> by hand and pass ResultTransformer<T>.Generated<TProjection>()"
            );
    }

    /// <summary>
    /// TORP0053 is reported and does not block, like TORP0020: the member reads NULL as null, so a
    /// project can lower or suppress it.
    /// </summary>
    [Test]
    public async Task AnObliviousMemberIsReportedAndStillProjected()
    {
        const string legacy = """
            #nullable disable
            namespace Shop;

            public sealed class Legacy
            {
                public string Name { get; set; }

                public int Count { get; set; }
            }
            """;

        var (run, output) = ProjectionHarness.Run(legacy, ShopDtos.CallOf("Legacy"));

        await Assert.That(ProjectionHarness.ReportedIds(run)).IsEqualTo("TORP0053");
        await Assert
            .That(run.Diagnostics.Single().GetMessage(null))
            .Contains("'Name' of 'Shop.Legacy'");
        await Assert.That(ProjectionHarness.Problems(output)).IsEqualTo("");

        var projection = GeneratedProjection.Behind(ProjectionHarness.LoadCompiled(output));

        _ = projection.Read(("name", null), ("count", 1));
    }

    /// <summary>A struct needs no diagnostic: the constraint already rejects it (CS0452).</summary>
    [Test]
    public async Task AStructIsLeftToTheCompiler()
    {
        var (run, output) = ProjectionHarness.Run(
            Application(
                "public struct Point { }",
                "public static object Use() => Transformers.AliasToBean<Point>();"
            )
        );

        await Assert.That(ProjectionHarness.ReportedIds(run)).IsEqualTo("");
        await Assert.That(ProjectionHarness.Problems(output)).Contains("CS0452");
    }

    private static string Generic(string call) =>
        $"public static object Use<T>() where T : class => {call};";

    private static string Application(string declarations, string members) => $$"""
        using System;
        using System.Linq;
        using Torpor.Sessions.Queries;

        namespace Shop;

        {{declarations}}

        public static class Calls
        {
            {{members}}
        }
        """;
}
