using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Torpor.Generators.Mapping;
using static Torpor.Generators.Tests.Mapping.TphEmissionSources;

namespace Torpor.Generators.Tests.Mapping;

/// <summary>
/// The code generated for table-per-hierarchy mappings (ADR-0034, Slice 3): it compiles without
/// warnings, its accessors resolve against the domain as it runs, and its registry names every type.
/// </summary>
public sealed class TphEmissionTests
{
    [Test]
    public async Task ADeepHierarchyGeneratesOnePersistenceThatCompilesAndVerifies()
    {
        var generated = Generate(LedgerDomain, LedgerMappings);

        await Assert.That(generated.Exception).IsNull();
        await Assert.That(generated.Diagnostics).IsEmpty();
        await Assert.That(generated.CompilerMessages).IsEmpty();
        await Assert.That(generated.Verify()).IsEqualTo("");

        await Assert.That(generated.Count("internal sealed class EntryPersistence")).IsEqualTo(1);
        await Assert.That(generated.Count("internal readonly struct EntrySnapshot")).IsEqualTo(1);
        await Assert.That(generated.Count("MovementPersistence")).IsEqualTo(0);
        await Assert.That(generated.Count("catalog.Add<")).IsEqualTo(1);
    }

    /// <summary>A subclass is registered with the values of every concrete type in its subtree.</summary>
    [Test]
    [Arguments("Movement", "\"credit\", \"debit\", \"installment\"")]
    [Arguments("Credit", "\"credit\", \"installment\"")]
    [Arguments("InstallmentCredit", "\"installment\"")]
    [Arguments("Debit", "\"debit\"")]
    [Arguments("Marker", "\"marker\"")]
    public async Task ASubclassIsRegisteredWithTheValuesOfItsSubtree(string type, string values)
    {
        var generated = Generate(LedgerDomain, LedgerMappings);
        var registration =
            $"catalog.AddSubclass<global::Shop.Entry, global::Shop.{type}>(global::Torpor.Sessions.DiscriminatorFilter.Of({values}));";

        await Assert.That(generated.Count(registration)).IsEqualTo(1);
    }

    [Test]
    public async Task AFilterHoldsTheStoredValueOfEveryDiscriminatorKind()
    {
        var generated = Generate(KindsDomain, KindsMappings);

        foreach (
            var filter in new[]
            {
                "Login>(global::Torpor.Sessions.DiscriminatorFilter.Of(2));",
                "Savings>(global::Torpor.Sessions.DiscriminatorFilter.Of('s'));",
                "Refund>(global::Torpor.Sessions.DiscriminatorFilter.Of(\"refund\"));",
                "Circle>(global::Torpor.Sessions.DiscriminatorFilter.Of(global::",
                "Engineer>(global::Torpor.Sessions.DiscriminatorFilter.Of(global::",
                "Alto>(global::Torpor.Sessions.DiscriminatorFilter.NativeEnum(\"shop.mood\", global::",
            }
        )
        {
            await Assert.That(generated.Count(filter)).IsEqualTo(1);
        }
    }

    /// <summary>No row can be of an abstract class with nothing concrete below it, so nothing reads it.</summary>
    [Test]
    public async Task AnAbstractSubclassWithoutAConcreteTypeIsNotRegistered()
    {
        var generated = Generate(
            LedgerDomain + "public abstract class Hollow : Entry { }",
            LedgerMappings
                + "public sealed class HollowMapping : SubclassMapping<Hollow> { public HollowMapping() { } }"
        );

        await Assert.That(generated.Diagnostics.Count()).IsEqualTo(1);
        await Assert
            .That(generated.Diagnostics.Single())
            .Contains("warning TORP0168: 'Shop.Hollow' is abstract");
        await Assert.That(generated.CompilerMessages).IsEmpty();
        await Assert.That(generated.Count("global::Shop.Hollow>(")).IsEqualTo(0);
        await Assert.That(generated.Count("static class HollowColumns")).IsEqualTo(0);
        await Assert.That(generated.Count("catalog.AddSubclass<")).IsEqualTo(5);
        await Assert.That(generated.Count("static class DebitColumns")).IsEqualTo(1);
    }

    [Test]
    public async Task EverySubclassHasColumnsWithTheInheritedOnes()
    {
        var generated = Generate(LedgerDomain, LedgerMappings);
        var columns = generated.File("InstallmentCreditMapping.Columns");

        await Assert.That(generated.CompilerMessages).IsEmpty();
        await Assert.That(columns).Contains("static class InstallmentCreditColumns");

        foreach (
            var declaration in new[]
            {
                "TextColumn<global::Shop.InstallmentCredit, string> Reference",
                "Column<global::Shop.InstallmentCredit, global::Shop.Money> Amount",
                "TextColumn<global::Shop.InstallmentCredit, string> Code",
                "Column<global::Shop.InstallmentCredit, int> Installments",
                "EntryPersistence.CriteriaShape, 14,",
            }
        )
        {
            await Assert.That(columns).Contains(declaration);
        }

        await Assert.That(columns).DoesNotContain("debit_code");
        await Assert.That(columns).DoesNotContain("\"kind\"");
    }

    [Test]
    public async Task ASubclassOfACompositeKeyComparesTheWholeKeyThroughItsRoot()
    {
        var generated = Generate(
            """
            using System;

            namespace Shop;

            public readonly record struct OrderKey(int Shop, int Number);

            public class Order
            {
                private OrderKey _id;
                public OrderKey Id => _id;
            }

            public sealed class Rush : Order { }
            """,
            """
            using Shop;
            using Torpor.Mapping;

            namespace Shop.Persistence;

            public sealed class OrderMapping : ClassMapping<Order>
            {
                public OrderMapping()
                {
                    Table("orders");
                    ComponentAsId<OrderKey>("_id", key =>
                    {
                        key.Property(value => value.Shop).Column("shop");
                        key.Property(value => value.Number).Column("number");
                    });
                    Discriminator<string>("kind");
                    DiscriminatorValue("order");
                }
            }

            public sealed class RushMapping : SubclassMapping<Rush>
            {
                public RushMapping()
                {
                    DiscriminatorValue("rush");
                }
            }
            """
        );

        await Assert.That(generated.Diagnostics).IsEmpty();
        await Assert.That(generated.CompilerMessages).IsEmpty();
        await Assert
            .That(generated.File("RushMapping.Columns"))
            .Contains(
                "IdentifierCriteria.RootEq<global::Shop.Rush, global::Shop.Order, global::Shop.OrderKey, "
            );
    }

    /// <summary>A subclass column named like a generated member of its columns class, which holds inherited ones.</summary>
    [Test]
    [Arguments(
        "public sealed class Rush : Order { private int _idEq; }",
        "Field<int>(\"_idEq\").Column(\"ideq\");"
    )]
    [Arguments(
        "public sealed class Rush : Order { private int _rushColumns; }",
        "Field<int>(\"_rushColumns\").Column(\"c\");"
    )]
    public async Task ASubclassColumnNamedLikeAGeneratedMemberIsRefused(
        string subclass,
        string field
    )
    {
        var generated = Generate(
            """
            using System;

            namespace Shop;

            public readonly record struct OrderKey(int Shop, int Number);

            public class Order
            {
                private OrderKey _id;
            }

            """ + subclass,
            $$"""
            using Shop;
            using Torpor.Mapping;

            namespace Shop.Persistence;

            public sealed class OrderMapping : ClassMapping<Order>
            {
                public OrderMapping()
                {
                    Table("orders");
                    ComponentAsId<OrderKey>("_id", key =>
                    {
                        key.Property(value => value.Shop).Column("shop");
                        key.Property(value => value.Number).Column("number");
                    });
                    Discriminator<string>("kind");
                    DiscriminatorValue("order");
                }
            }

            public sealed class RushMapping : SubclassMapping<Rush>
            {
                public RushMapping()
                {
                    DiscriminatorValue("rush");
                    {{field}}
                }
            }
            """
        );

        await Assert.That(generated.Diagnostics.Single()).Contains("error TORP0040");
        await Assert.That(generated.CompilerMessages).IsEmpty();
    }

    /// <summary>A subclass field may hide an ancestor's, and both would name one descriptor.</summary>
    [Test]
    public async Task ASubclassColumnNamedLikeAnInheritedOneIsRefused()
    {
        var generated = Generate(
            LedgerDomain
                + "public sealed class Shadow : Entry { private string _reference = \"\"; }",
            LedgerMappings
                + """
                public sealed class ShadowMapping : SubclassMapping<Shadow>
                {
                    public ShadowMapping()
                    {
                        DiscriminatorValue("shadow");
                        Field<string>("_reference").Column("shadow_reference");
                    }
                }
                """
        );

        await Assert.That(generated.Diagnostics.Single()).Contains("error TORP0008");
    }

    /// <summary>Canonical order: root columns, discriminator, then subtypes by mapping name.</summary>
    [Test]
    public async Task ShapeColumnsFollowTheCanonicalOrder()
    {
        var persistence = Generate(LedgerDomain, LedgerMappings).Persistence("EntryMapping");

        await Assert
            .That(persistence)
            .Contains(
                "new string[] { \"id\", \"tenant_id\", \"version\", \"reference\", \"fee\", \"kind\", "
                    + "\"credit_code\", \"origin_street\", \"origin_number\", \"note\", "
                    + "\"debit_code\", \"overdraft\", \"requested\", "
                    + "\"installments\", \"type_tag\", "
                    + "\"amount\", \"channel\" },"
            );
        await Assert.That(persistence).Contains("rootColumnCount: 5, discriminatorOrdinal: 5);");
    }

    [Test]
    public async Task EveryDiscriminatorKindAndVersionVariantCompilesAndVerifies()
    {
        var generated = Generate(KindsDomain, KindsMappings);

        await Assert.That(generated.Exception).IsNull();
        await Assert.That(generated.Diagnostics).IsEmpty();
        await Assert.That(generated.CompilerMessages).IsEmpty();
        await Assert.That(generated.Verify()).IsEqualTo("");
        await Assert.That(generated.Count("internal sealed class ")).IsGreaterThanOrEqualTo(6);

        await Assert
            .That(generated.Persistence("EventMapping"))
            .Contains("private const int DiscriminatorValue0 = 1;");
        await Assert
            .That(generated.Persistence("AccountMapping"))
            .Contains("private const char DiscriminatorValue1 = 's';");
        await Assert
            .That(generated.Persistence("FigureMapping"))
            .Contains("private static readonly int DiscriminatorValue0 = global::");
        await Assert
            .That(generated.Persistence("WorkerMapping"))
            .Contains("private static readonly string DiscriminatorValue0 = global::");
        await Assert
            .That(generated.Persistence("VoiceMapping"))
            .Contains("sink.AddWithDatabaseType(DiscriminatorValue0, \"shop.mood\");");
    }

    [Test]
    public async Task AnImmutableRootKeepsAnEmptySnapshot()
    {
        var generated = Generate(KindsDomain, KindsMappings);

        await Assert
            .That(generated.Persistence("EventMapping"))
            .Contains("internal readonly struct EventSnapshot { }");
    }

    /// <summary>
    /// An edit of one subclass mapping leaves every other hierarchy cached, one file per hierarchy
    /// as a project lays them out.
    /// </summary>
    [Test]
    public async Task AnEditOfOneSubclassLeavesTheOtherMappingsCached()
    {
        var files = OneFilePerHierarchy(KindsMappings);
        var compilation = GeneratorHarness.CompilationAgainst(
            GeneratorHarness.CompileReferenceAssembly(KindsDomain),
            files
        );
        var driver = GeneratorHarness.Driver().RunGenerators(compilation);

        var tree = compilation.SyntaxTrees.Single(candidate =>
            candidate.ToString().Contains("class SavingsMapping", StringComparison.Ordinal)
        );
        var edited = tree.ToString().Replace("Column(\"rate\")", "Column(\"interest\")");

        driver = driver.RunGenerators(
            compilation.ReplaceSyntaxTree(
                tree,
                tree.WithChangedText(SourceText.From(edited, Encoding.UTF8))
            )
        );

        var result = driver.GetRunResult().Results.Single();

        var reasons = result
            .TrackedSteps[MappingPipeline.ResolveStep]
            .SelectMany(step => step.Outputs)
            .Select(output => (Name: ((MappingResult)output.Value).Map?.EntityName, output.Reason))
            .Where(output => output.Name is not null)
            .ToDictionary(output => output.Name!, output => output.Reason);

        await Assert.That(result.Exception).IsNull();
        await Assert.That(reasons["Account"]).IsEqualTo(IncrementalStepRunReason.Modified);

        foreach (var untouched in new[] { "Event", "Ticket", "Figure", "Worker", "Voice" })
        {
            await Assert.That(reasons[untouched]).IsNotEqualTo(IncrementalStepRunReason.Modified);
        }
    }

    /// <summary>Splits mappings at each root, keeping the header of the file in every part.</summary>
    [Test]
    [Arguments("int", "AsInteger()", "(Kind)(-1)")]
    [Arguments("int", "AsInteger()", "Kind.@class")]
    [Arguments("int", "AsString()", "Kind.@class")]
    [Arguments("ulong", "AsString()", "(Kind)ulong.MaxValue")]
    public async Task AnEnumDiscriminatorValueIsWrittenAsCompilableCode(
        string underlying,
        string storage,
        string value
    )
    {
        var domain = $$"""
            using System;
            namespace Shop;
            public enum Kind : {{underlying}} { @class, Other }
            public abstract class Entry { private Guid _id; public Guid Id => _id; }
            public sealed class Card : Entry { }
            """;
        var mappings = $$"""
            using Shop;
            using Torpor.Mapping;
            namespace Shop.Persistence;
            public sealed class EntryMapping : ClassMapping<Entry>
            {
                public EntryMapping()
                {
                    Table("entries");
                    Id<System.Guid>("_id");
                    Discriminator<Kind>("kind").{{storage}};
                }
            }
            public sealed class CardMapping : SubclassMapping<Card>
            {
                public CardMapping()
                {
                    DiscriminatorValue({{value}});
                }
            }
            """;

        var generated = Generate(domain, mappings);

        await Assert.That(generated.Exception).IsNull();
        await Assert.That(generated.Diagnostics).IsEmpty();
        await Assert.That(generated.CompilerMessages).IsEmpty();
        await Assert.That(generated.Verify()).IsEqualTo("");
    }

    private static string[] OneFilePerHierarchy(string mappings)
    {
        const string declaration = "public sealed class ";

        var parts = mappings.Split(declaration);
        var files = new List<string>();

        foreach (var part in parts.Skip(1))
        {
            if (part.Contains(": ClassMapping<", StringComparison.Ordinal))
            {
                files.Add(parts[0] + declaration + part);
            }
            else
            {
                files[files.Count - 1] += declaration + part;
            }
        }

        return [.. files];
    }

    private static Generated Generate(string domain, string mappings)
    {
        var compilation = GeneratorHarness.CompilationAgainst(
            GeneratorHarness.CompileReferenceAssembly(domain),
            mappings
        );
        var driver = GeneratorHarness
            .Driver()
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);

        return new Generated(domain, driver.GetRunResult(), output);
    }

    private sealed class Generated(string domain, GeneratorDriverRunResult run, Compilation output)
    {
        public Exception? Exception => run.Results.Single().Exception;

        /// <summary>The warnings and errors of the generator; the JSON mapping reports an information.</summary>
        public IEnumerable<string> Diagnostics =>
            run
                .Diagnostics.Where(diagnostic => diagnostic.Severity >= DiagnosticSeverity.Warning)
                .Select(diagnostic => diagnostic.ToString());

        public IEnumerable<string> CompilerMessages =>
            output
                .GetDiagnostics()
                .Where(diagnostic => diagnostic.Severity >= DiagnosticSeverity.Warning)
                .Select(diagnostic => diagnostic.ToString());

        public string Verify() =>
            PersistenceVerification.Problems(
                GeneratorHarness.CompileDomainAssembly(domain),
                GeneratorHarness.Emit(output)
            );

        public string Persistence(string mapping) =>
            run
                .GeneratedTrees.Single(tree =>
                    tree.FilePath.EndsWith($"{mapping}.g.cs", StringComparison.Ordinal)
                )
                .ToString();

        public string File(string hint) =>
            run
                .GeneratedTrees.Single(tree =>
                    tree.FilePath.EndsWith($".{hint}.g.cs", StringComparison.Ordinal)
                )
                .ToString();

        public int Count(string text) =>
            run.GeneratedTrees.Sum(tree =>
                tree.ToString().Split([text], StringSplitOptions.None).Length - 1
            );
    }
}
