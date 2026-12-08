using System;
using System.Linq;
using System.Threading.Tasks;

namespace Torpor.Generators.Tests.Contexts;

/// <summary>
/// Source a developer has typed halfway, or that the compiler refuses on its own. The generator
/// must not throw on any of it: a throw is CS8785 and removes every generated file, the mappings'
/// included. <see cref="ContextHarness.Run"/> fails a test whose run has an exception, and each
/// test pins what is generated or reported instead.
/// </summary>
public sealed class UnfinishedSourceTests
{
    [Test]
    public async Task AnUnboundGenericTypeListedAsAnAggregateIsAnEntityWithoutAMapping()
    {
        var source = LedgerOf("[Aggregate(typeof(List<>))]\n[Aggregate(typeof(Order))]");

        var (run, _) = ContextHarness.Run(source);
        var diagnostic = ContextHarness.Reported(source).Single();

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0073");

        await Assert
            .That(diagnostic.GetMessage(System.Globalization.CultureInfo.InvariantCulture))
            .StartsWith("'List<>' is listed as an aggregate of 'Ledger' but has no ClassMapping");

        await Assert
            .That(ContextHarness.ContextSourceOf(run, "Ledger"))
            .Contains("class OrderRepository");

        await Assert.That(MappingsAreGenerated(run)).IsTrue();
    }

    [Test]
    [Arguments("[Aggregate(typeof(Missing))]")]
    [Arguments("[Aggregate(typeof())]")]
    [Arguments("[Aggregate()]")]
    [Arguments("[Aggregate(null)]")]
    [Arguments("[Aggregate(new[] { typeof(Customer) })]")]
    [Arguments("[Aggregate(typeof(Customer), typeof(Order))]")]
    public async Task AnAttributeTheCompilerRefusesListsNothingAndTheOthersAreGenerated(
        string attribute
    )
    {
        var source = LedgerOf($"{attribute}\n[Aggregate(typeof(Order))]");

        var (run, _) = ContextHarness.Run(source);
        var generated = ContextHarness.ContextSourceOf(run, "Ledger");

        await Assert.That(ContextHarness.Reported(source)).IsEmpty();
        await Assert.That(generated).Contains("class OrderRepository");
        await Assert.That(generated).DoesNotContain("CustomerRepository");
        await Assert.That(MappingsAreGenerated(run)).IsTrue();
    }

    [Test]
    [Arguments("Property = ")]
    [Arguments("Property = 5")]
    [Arguments("Property = null")]
    [Arguments("""Property = new[] { "Buyers" }""")]
    [Arguments("Repository = typeof(Customer)")]
    public async Task ANamedArgumentThatIsNotATextLeavesTheNameAsItWouldBeWithoutIt(string argument)
    {
        var source = LedgerOf($"[Aggregate(typeof(Customer), {argument})]");

        var (run, _) = ContextHarness.Run(source);
        var generated = ContextHarness.ContextSourceOf(run, "Ledger");

        await Assert.That(ContextHarness.Reported(source)).IsEmpty();

        await Assert
            .That(generated)
            .Contains(
                "public CustomerRepository Customers => this._customers ??= new CustomerRepository(this.Session);"
            );

        await Assert.That(MappingsAreGenerated(run)).IsTrue();
    }

    [Test]
    [Arguments("public partial ValueTask<> Find(string notes);")]
    [Arguments("public partial ValueTask<IList<>> Find(string notes);")]
    [Arguments("public partial ValueTask<Dictionary<,>> Find(string notes);")]
    [Arguments("public partial ValueTask<Missing> Find(string notes);")]
    [Arguments("public partial ValueTask<IList<Missing>> Find(string notes);")]
    [Arguments("public partial Missing<Order> Find(string notes);")]
    [Arguments("public partial ValueTask<long> Find(Missing notes);")]
    [Arguments("public partial ValueTask<long> Find(IList<> notes);")]
    [Arguments("public partial ValueTask<long> Find(string);")]
    [Arguments("public partial ValueTask<long> Find(string notes, );")]
    public async Task AMethodWhoseSignatureTheCompilerRefusesIsLeftToTheCompiler(string declaration)
    {
        var part = ContextSources.OrderRepositoryPart(declaration);

        var (run, _) = ContextHarness.Run(ContextSources.TradingSession, part);
        var generated = ContextHarness.ContextSourceOf(run, "TradingSession");

        await Assert.That(ContextHarness.Reported(ContextSources.TradingSession, part)).IsEmpty();
        await Assert.That(generated).Contains("sealed partial class OrderRepository");
        await Assert.That(ContextHarness.ImplementationOf(generated, "Find")).IsEqualTo("");
        await Assert.That(MappingsAreGenerated(run)).IsTrue();
    }

    [Test]
    public async Task AnUnfinishedMethodInANestedClassThatIsNoRepositoryIsLeftToTheCompiler()
    {
        var source = ContextSources.PersistenceFile(
            """
            [Aggregate(typeof(Order))]
            public sealed partial class Ledger
            {
                private sealed partial class Notes
                {
                    public partial ValueTask<> Find(string notes);
                }
            }
            """
        );

        var (run, _) = ContextHarness.Run(source);

        await Assert.That(ContextHarness.Reported(source)).IsEmpty();

        await Assert
            .That(ContextHarness.ContextSourceOf(run, "Ledger"))
            .Contains("class OrderRepository");
    }

    [Test]
    public async Task TwoContextsOfOneNameInATypeAndInItsGenericNamesakeGetAFileEach()
    {
        var source = ContextSources.PersistenceFile(
            """
            public static partial class Modules
            {
                [Aggregate(typeof(Order))]
                public sealed partial class Ledger;
            }

            public static partial class Modules<TMarker>
            {
                [Aggregate(typeof(Customer))]
                public sealed partial class Ledger;
            }
            """
        );

        var (run, output) = ContextHarness.Run(source);

        var contexts = ContextHarness.ContextSourcesOf(run.Results.Single(), "Ledger");

        await Assert.That(contexts.Count).IsEqualTo(2);

        await Assert
            .That(
                contexts.Count(text =>
                    text.Contains("partial class Modules<TMarker>", StringComparison.Ordinal)
                )
            )
            .IsEqualTo(1);

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    public async Task ANestedClassNamedByTheSuffixAloneIsNotARepository()
    {
        var source = ContextSources.PersistenceFile(
            """
            [Aggregate(typeof(Order))]
            public sealed partial class Ledger
            {
                public sealed partial class Repository
                {
                    public partial ValueTask<long> CountAll();
                }
            }
            """
        );

        var (run, _) = ContextHarness.Run(source);

        await Assert.That(ContextHarness.Reported(source)).IsEmpty();
        await Assert.That(ContextHarness.ContextSourceOf(run, "Ledger")).DoesNotContain("CountAll");
    }

    [Test]
    public async Task AGenericNestedClassNamedAsARepositoryIsNotTheRepository()
    {
        var source = ContextSources.PersistenceFile(
            """
            [Aggregate(typeof(Order))]
            public sealed partial class Ledger
            {
                public sealed partial class OrderRepository<TMarker>
                {
                    public partial ValueTask<long> CountAll();
                }
            }
            """
        );

        var (run, _) = ContextHarness.Run(source);
        var generated = ContextHarness.ContextSourceOf(run, "Ledger");

        await Assert.That(ContextHarness.Reported(source)).IsEmpty();
        await Assert.That(generated).Contains("public sealed partial class OrderRepository");
        await Assert.That(generated).DoesNotContain("CountAll");
    }

    [Test]
    public async Task AContextOfTheGlobalNamespaceIsGenerated()
    {
        const string source = """
            using Shop;
            using Torpor.Contexts;

            [Aggregate(typeof(Order))]
            public sealed partial class Ledger;
            """;

        var (run, output) = ContextHarness.Run(source);

        await Assert
            .That(ContextHarness.ContextSourceOf(run, "Ledger"))
            .Contains("class OrderRepository");

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    public async Task TwoContextsWhoseNamesDifferByACharacterAFileNameCannotHoldGetAFileEach()
    {
        // U+203F joins the parts of an identifier as '_' does, and no hint name can hold it.
        var source = ContextSources.PersistenceFile(
            """
            [Aggregate(typeof(Order))]
            public sealed partial class Led\u203Fger;

            [Aggregate(typeof(Customer))]
            public sealed partial class Led_ger;
            """
        );

        var (run, output) = ContextHarness.Run(source);

        var contexts = run
            .Results.Single()
            .GeneratedSources.Count(generated =>
                generated.HintName.EndsWith(".Context.g.cs", StringComparison.Ordinal)
            );

        await Assert.That(contexts).IsEqualTo(2);
        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    public async Task TwoContextsWhoseNamesDifferOnlyByCaseGetAFileEach()
    {
        // A generator's file names are compared ignoring case.
        var source = ContextSources.PersistenceFile(
            """
            [Aggregate(typeof(Order))]
            public sealed partial class Ledger;

            [Aggregate(typeof(Customer))]
            public sealed partial class ledger;
            """
        );

        var (run, output) = ContextHarness.Run(source);

        await Assert
            .That(ContextHarness.ContextSourceOf(run, "Ledger"))
            .Contains("OrderRepository");

        await Assert
            .That(ContextHarness.ContextSourceOf(run, "ledger"))
            .Contains("CustomerRepository");

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
        await Assert.That(MappingsAreGenerated(run)).IsTrue();
    }

    [Test]
    public async Task AContextNamedByAKeywordIsWrittenEscaped()
    {
        var source = ContextSources.PersistenceFile(
            """
            [Aggregate(typeof(Order))]
            public sealed partial class @event
            {
                public sealed partial class OrderRepository
                {
                    public partial ValueTask<Order> @new(OrderNumber number);
                }
            }
            """
        );

        var (run, output) = ContextHarness.Run(source);
        var generated = ContextHarness.ContextSourceOf(run, "event");

        await Assert.That(ContextHarness.Reported(source)).IsEmpty();
        await Assert.That(generated).Contains("partial class @event : ");

        await Assert
            .That(generated)
            .Contains("public @event(global::Torpor.Sessions.ISession session)");

        await Assert.That(generated).Contains("\"event.OrderRepository.new found no row");
        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    public async Task AContextWhoseOnlyAggregateIsRefusedStillGetsItsBaseAndItsConstructor()
    {
        var source = LedgerOf("[Aggregate(typeof(Person))]");

        var (run, output) = ContextHarness.Run(source);
        var generated = ContextHarness.ContextSourceOf(run, "Ledger");

        await Assert.That(ContextHarness.Reported(source).Single().Id).IsEqualTo("TORP0073");

        await Assert
            .That(generated)
            .Contains("public Ledger(global::Torpor.Sessions.ISession session)");

        await Assert.That(generated).DoesNotContain("Repository");
        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    [Arguments("public sealed partial class Ledger { private int _orders; }")]
    [Arguments("public sealed partial class Ledger { public int Orders => 1; }")]
    [Arguments("public sealed partial class Ledger { public Ledger() { } }")]
    [Arguments("public sealed partial class Ledger { public sealed class OrderRepository { } }")]
    [Arguments("public sealed partial class Ledger { public partial struct OrderRepository { } }")]
    [Arguments(
        "public sealed partial class Ledger { public static partial class OrderRepository { } }"
    )]
    [Arguments(
        "public sealed partial class Ledger { public sealed partial class OrderRepository { internal OrderRepository(ISession session) { } } }"
    )]
    [Arguments(
        "public sealed partial class Ledger { public sealed partial class OrderRepository { public int Session => 1; } }"
    )]
    [Arguments(
        "public sealed partial class Ledger { public sealed partial class OrderRepository { public Order? Get(Guid id) => null; } }"
    )]
    public async Task AMemberWrittenByHandThatClashesWithAGeneratedOneIsLeftToTheCompiler(
        string declaration
    )
    {
        var source = ContextSources.PersistenceFile($"[Aggregate(typeof(Order))]\n{declaration}");

        var (run, output) = ContextHarness.Run(source);

        // No rule of the context covers these: the generator still runs, generates the context
        // and reports nothing, and the compiler refuses the clash.
        await Assert.That(ContextHarness.Reported(source)).IsEmpty();

        await Assert
            .That(ContextHarness.ContextSourceOf(run, "Ledger"))
            .Contains("OrderRepository");

        await Assert.That(ContextHarness.ErrorsOf(output)).IsNotEqualTo("");
        await Assert.That(MappingsAreGenerated(run)).IsTrue();
    }

    private static string LedgerOf(string attributes) =>
        ContextSources.PersistenceFile($"{attributes}\npublic sealed partial class Ledger;");

    /// <summary>Whether the run still gave the persistence of the trading mappings.</summary>
    private static bool MappingsAreGenerated(Microsoft.CodeAnalysis.GeneratorDriverRunResult run) =>
        run
            .Results.Single()
            .GeneratedSources.Any(generated =>
                generated.HintName.EndsWith("OrderMapping.Columns.g.cs", StringComparison.Ordinal)
            );
}
