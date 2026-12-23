using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Torpor.Generators.Contexts;
using Torpor.Generators.Contexts.Queries.Text;

namespace Torpor.Generators.Tests.Contexts;

/// <summary>
/// What re-emits a context with <c>[Query]</c> methods, and text typed halfway (ADR-0023, slice 3).
/// </summary>
public sealed class TextQueryPipelineTests
{
    private const string Cached = nameof(IncrementalStepRunReason.Cached);

    private const string Query =
        """[Query("from o in Orders where o.Priority == p orderby o.Id select o")] public partial ValueTask<IList<Order>> Find(int p);""";

    private static readonly string[] Texts =
    [
        "from o in Orders where o.Priority == p && (o.Notes == null || !ids.Contains(o.Id)) orderby o.Total.Amount descending select o",
        "from o in Orders join c in Customers on o.CustomerId equals c.Id let x = 1 select new { x }",
        "from o in Orders group o by o.Status into g where g.Key == s select g",
        "from o in Orders where o.Notes == \"a\\\"b\" && o.Priority == 'c' select o;",
    ];

    /// <summary>Every beginning, every end and every text with one character missing.</summary>
    public static IEnumerable<Func<int>> EveryText() =>
        Enumerable.Range(0, Texts.Length).Select(index => new Func<int>(() => index));

    [Test]
    [MethodDataSource(nameof(EveryText))]
    public async Task HalfTypedTextIsReadWithoutThrowing(int index)
    {
        var text = Texts[index];

        var cuts = Enumerable
            .Range(0, text.Length + 1)
            .SelectMany(at =>
                new[]
                {
                    text[..at],
                    text[at..],
                    at < text.Length ? text.Remove(at, 1) : text,
                    text.Insert(at, "("),
                    text.Insert(at, "\""),
                }
            )
            .ToList();

        var thrown = cuts.Where(cut => Record(cut) is not null).ToList();

        await Assert.That(thrown).IsEmpty();
    }

    [Test]
    [Arguments("""[Query(""")]
    [Arguments("""[Query()] public partial ValueTask<long> Find();""")]
    [Arguments("""[Query(null)] public partial ValueTask<long> Find();""")]
    [Arguments("""[Query(Missing.Text)] public partial ValueTask<long> Find();""")]
    [Arguments(
        """[Query("from o in Orders where o. == p select o")] public partial ValueTask<long> Find(int p);"""
    )]
    [Arguments(
        """[Query("from o in Orders where o.Priority == select o")] public partial ValueTask<long> Find(Missing p);"""
    )]
    [Arguments(
        """[Query("from o in Orders select o")] public partial ValueTask<long> Find(Torpor.Sessions.Associations.Association<Missing> p);"""
    )]
    [Arguments(
        """[Query("from o in Orders select o")] public partial ValueTask<long> Find(Missing[] p)"""
    )]
    public async Task HalfTypedSourceDoesNotThrow(string members)
    {
        // Run throws when the generator does.
        var run = ContextHarness.Run(
            ContextSources.TradingSession,
            ContextSources.OrderRepositoryPart(members)
        );

        await Assert.That(run.Run.Results.Single().Exception).IsNull();
    }

    [Test]
    public async Task AnEditInAnUnrelatedFileDoesNotRunTheBindingAgain()
    {
        var compilation = ContextHarness.Compilation(
            ContextSources.TradingSession,
            ContextSources.OrderRepositoryPart(Query),
            "namespace Shop.Persistence; public static class Unrelated { }"
        );

        var edited = ContextHarness.WithFile(
            compilation,
            3,
            "namespace Shop.Persistence; public static class Unrelated { public static int N; }"
        );

        var result = ContextHarness.RunAfterEdit(compilation, edited);

        await Assert
            .That(ContextHarness.ReasonsOf(result, ContextPipeline.SelectStep, "TradingSession"))
            .IsEqualTo(Cached);

        await Assert
            .That(ContextHarness.ReasonsOf(result, ContextPipeline.EmitStep, "TradingSession"))
            .IsEqualTo(Cached);
    }

    [Test]
    public async Task EditingTheTextEmitsTheContextAgain()
    {
        var compilation = ContextHarness.Compilation(
            ContextSources.TradingSession,
            ContextSources.OrderRepositoryPart(Query)
        );

        var edited = ContextHarness.WithFile(
            compilation,
            2,
            ContextSources.OrderRepositoryPart(Query.Replace("o.Priority == p", "o.Priority > p"))
        );

        var source = ContextHarness.ContextSourceOf(
            ContextHarness.RunAfterEdit(compilation, edited),
            "TradingSession"
        );

        await Assert.That(source).Contains(".Priority.Gt(@p)");
    }

    private static Exception? Record(string text)
    {
        try
        {
            _ = QueryTextReader.Read(text);

            return null;
        }
        catch (Exception exception)
        {
            return exception;
        }
    }
}
