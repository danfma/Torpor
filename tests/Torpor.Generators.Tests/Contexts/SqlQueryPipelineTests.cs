using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Torpor.Generators.Contexts;

namespace Torpor.Generators.Tests.Contexts;

/// <summary>
/// What re-emits a context with <c>[Sql]</c> queries, and source typed halfway (ADR-0023, slice 2):
/// editing the text re-emits that context only, an entity a placeholder names is a dependency
/// of the context, and nothing the generator reads makes it throw.
/// </summary>
public sealed class SqlQueryPipelineTests
{
    private const string Cached = nameof(IncrementalStepRunReason.Cached);

    private const string Modified = nameof(IncrementalStepRunReason.Modified);

    private const string DirectorySession = """
        using Shop;
        using Torpor.Contexts;

        namespace Shop.Persistence;

        [Aggregate(typeof(Customer))]
        public sealed partial class DirectorySession;
        """;

    private const string Count =
        """[Sql("SELECT count(*) FROM {Order} WHERE {Order.Status} = :status")] public partial ValueTask<long> Count(OrderStatus status);""";

    [Test]
    public async Task EditingTheTextReEmitsThatContextOnly()
    {
        var compilation = ContextHarness.Compilation(
            ContextSources.TradingSession,
            ContextSources.OrderRepositoryPart(Count),
            DirectorySession
        );

        var edited = ContextHarness.WithFile(
            compilation,
            2,
            ContextSources.OrderRepositoryPart(
                Count.Replace("count(*)", "count(1)", StringComparison.Ordinal)
            )
        );

        var result = ContextHarness.RunAfterEdit(compilation, edited);

        await Assert
            .That(ContextHarness.ContextSourceOf(result, "TradingSession"))
            .Contains("SELECT count(1) FROM");

        await Assert
            .That(ContextHarness.ReasonsOf(result, ContextPipeline.EmitStep, "TradingSession"))
            .IsEqualTo(Modified);

        await Assert
            .That(ContextHarness.ReasonsOf(result, ContextPipeline.EmitStep, "DirectorySession"))
            .IsEqualTo(Cached);
    }

    /// <summary>The entity a placeholder names is read for the query, so a change of its column re-emits the context; an entity it does not name changes nothing.</summary>
    [Test]
    public async Task AnEntityAPlaceholderNamesIsADependencyAndOneItDoesNotNameIsNot()
    {
        const string joined =
            """[Sql("SELECT {c.Name} FROM {Customer c}")] public partial ValueTask<IList<string?>> Names();""";

        var compilation = ContextHarness.Compilation(
            ContextSources.TradingSession,
            ContextSources.OrderRepositoryPart(joined)
        );

        var customerEdited = ContextHarness.WithFile(
            compilation,
            0,
            ContextSources.Mappings.Replace(
                """Field<string>("_name");""",
                "",
                StringComparison.Ordinal
            )
        );

        var attachmentEdited = ContextHarness.WithFile(
            compilation,
            0,
            ContextSources.Mappings.Replace(
                """Table("attachments");""",
                """Table("attached");""",
                StringComparison.Ordinal
            )
        );

        // Customer is listed by the context already, so name the unlisted OrderRemark in a second context.
        const string remarks = """
            using Shop;
            using Torpor.Contexts;
            using System.Threading.Tasks;
            using System.Collections.Generic;

            namespace Shop.Persistence;

            [Aggregate(typeof(Customer))]
            public sealed partial class Notes
            {
                public sealed partial class CustomerRepository
                {
                    [Sql("SELECT {r.Text} FROM {OrderRemark r}")]
                    public partial ValueTask<IList<string?>> Texts();
                }
            }
            """;

        var withRemarks = ContextHarness.Compilation(remarks);

        var remarkEdited = ContextHarness.WithFile(
            withRemarks,
            0,
            ContextSources.Mappings.Replace(
                """Field<string>("_text");""",
                "",
                StringComparison.Ordinal
            )
        );

        var unrelatedEdited = ContextHarness.WithFile(
            withRemarks,
            0,
            ContextSources.Mappings.Replace(
                """Table("order_events");""",
                """Table("events");""",
                StringComparison.Ordinal
            )
        );

        var customer = ContextHarness.RunAfterEdit(compilation, customerEdited);
        var attachment = ContextHarness.RunAfterEdit(compilation, attachmentEdited);
        var remark = ContextHarness.RunAfterEdit(withRemarks, remarkEdited);
        var unrelated = ContextHarness.RunAfterEdit(withRemarks, unrelatedEdited);

        await Assert
            .That(ContextHarness.ReasonsOf(customer, ContextPipeline.EmitStep, "TradingSession"))
            .IsEqualTo(Modified);

        await Assert
            .That(ContextHarness.ReasonsOf(attachment, ContextPipeline.EmitStep, "TradingSession"))
            .IsEqualTo(Cached);

        await Assert
            .That(ContextHarness.ReasonsOf(remark, ContextPipeline.EmitStep, "Notes"))
            .IsEqualTo(Modified);

        await Assert
            .That(ContextHarness.ReasonsOf(unrelated, ContextPipeline.EmitStep, "Notes"))
            .IsEqualTo(Cached);
    }

    /// <summary>The generator never throws on text it cannot make sense of, and what it refuses still compiles.</summary>
    [Test]
    [Arguments("""[Sql(""")]
    [Arguments("""[Sql()] public partial ValueTask<long?> Find();""")]
    [Arguments("""[Sql(null)] public partial ValueTask<long?> Find();""")]
    [Arguments("""[Sql(Missing.Text)] public partial ValueTask<long?> Find();""")]
    [Arguments("""[Sql("SELECT {")] public partial ValueTask<long?> Find();""")]
    [Arguments("""[Sql("{Order o}{o.")] public partial ValueTask<long?> Find();""")]
    [Arguments("""[Sql("SELECT :")] public partial ValueTask<long?> Find();""")]
    [Arguments("""[Sql("SELECT 1", RefreshEntity = )] public partial ValueTask<long?> Find();""")]
    [Arguments(
        """[Sql("SELECT 1", RefreshEntity = Missing.Value)] public partial ValueTask<long?> Find();"""
    )]
    [Arguments("""[Sql("SELECT 1", ReadOnly = )] public partial ValueTask<IList<Order>> Find();""")]
    [Arguments(
        """[Sql("SELECT 1", ReadOnly = Missing.Value)] public partial ValueTask<IList<Order>> Find();"""
    )]
    [Arguments("""[Sql("SELECT 1")] public partial ValueTask<Missing> Find();""")]
    [Arguments("""[Sql("SELECT 1")] public partial Missing Find();""")]
    [Arguments("""[Sql("SELECT 1")] public partial ValueTask<long?> Find(Missing m);""")]
    [Arguments("""[Sql("SELECT 1")] [Sql("SELECT 2")] public partial ValueTask<long?> Find();""")]
    [Arguments("""[Sql("SELECT 1")] public static partial ValueTask<long?> Find();""")]
    [Arguments(
        """[Sql("SELECT 1")] [System.Text.RegularExpressions.GeneratedRegex("a")] public partial ValueTask<long?> Find();"""
    )]
    [Arguments("""[Sql("SELECT 1")] public partial ValueTask<long?> Find(string;""")]
    [Arguments(
        """[Sql("SELECT 1")] public partial ValueTask<System.Collections.Generic.IList<>> Find();"""
    )]
    public async Task HalfTypedSourceNeverMakesTheGeneratorThrow(string declaration)
    {
        var (run, _) = ContextHarness.Run(
            ContextSources.TradingSession,
            ContextSources.OrderRepositoryPart(declaration)
        );

        // The mappings are generated whatever the declaration says, which a throw would remove.
        await Assert
            .That(
                run.Results.Single()
                    .GeneratedSources.Any(source =>
                        source.HintName.EndsWith("OrderMapping.g.cs", StringComparison.Ordinal)
                    )
            )
            .IsTrue();
    }

    /// <summary>A kind that does not accept an attribute combination leaves the method to the compiler, with the information TORP0097.</summary>
    [Test]
    public async Task AnotherGeneratorsAttributeOnASqlMethodLeavesItUnimplemented()
    {
        const string declaration =
            """[Sql("SELECT 1")] [System.Text.RegularExpressions.GeneratedRegex("a")] public partial ValueTask<long?> Find();""";

        var reported = ContextHarness.Reported(
            ContextSources.TradingSession,
            ContextSources.OrderRepositoryPart(declaration)
        );

        var (source, _) = ContextHarness.RunOrderRepository(declaration);

        await Assert.That(reported.Single().Id).IsEqualTo("TORP0097");
        await Assert.That(ContextHarness.ImplementationOf(source, "Find")).IsEqualTo("");
    }
}
