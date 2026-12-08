using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using Torpor.Generators.Tests.Domain;

namespace Torpor.Generators.Tests.Mapping;

/// <summary>
/// <c>ManyToOne</c> (ADR-0008): the foreign key column, its nullability, the diagnostics
/// TORP0028 to TORP0031 and the code generated for a reference.
/// </summary>
public sealed class ReferenceMappingTests
{
    private const string Domain = """
        using System;
        using Shop.LazyLoading;

        namespace Shop;

        public readonly record struct CustomerId(Guid Value);

        public sealed class Customer
        {
            private CustomerId _id;
        }

        public sealed class Order
        {
            private Guid _id;
            private LazyRef<Customer, CustomerId> _customer;
            private LazyRef<Customer, CustomerId> _referrer;
        }

        public sealed class Category
        {
            private Guid _id;
            private LazyRef<Category, Guid> _parent;
        }

        public sealed class Region
        {
            private Guid _id;
            private LazyRef<Country, Guid> _country;
        }

        public sealed class Country
        {
            private Guid _id;
            private LazyRef<Region, Guid> _capital;
        }
        """;

    private const string Mappings = """
        using System;
        using Shop;
        using Torpor.Conversion;
        using Torpor.Mapping;

        namespace Shop.Persistence;

        public sealed class CustomerIdConverter : IValueConverter<CustomerId, Guid>
        {
            public static Guid ToProvider(CustomerId value) => value.Value;

            public static CustomerId FromProvider(Guid value) => new(value);
        }

        public sealed class CustomerMapping : ClassMapping<Customer>
        {
            public CustomerMapping()
            {
                Table("customers");
                Id<CustomerId>("_id").ConvertedBy<CustomerIdConverter, Guid>();
            }
        }
        """;

    private const string OrderMapping = """
        using System;
        using Shop;
        using Torpor.Mapping;

        namespace Shop.Persistence;

        public sealed class OrderMapping : ClassMapping<Order>
        {
            public OrderMapping()
            {
                Table("orders");
                Id<Guid>("_id");
                ManyToOne<Customer, CustomerId>("_customer");
                ManyToOne<Customer?, CustomerId>("_referrer").Column("referrer_customer");
            }
        }
        """;

    [Test]
    public async Task GeneratesCodeThatCompilesWithoutDiagnostics()
    {
        var (run, output) = Run(Mappings, OrderMapping);

        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert.That(Problems(output)).IsEmpty();
    }

    [Test]
    public async Task ShapeIsOnlyTheTableTheColumnsAndTheKey()
    {
        var source = Persistence(Mappings, OrderMapping, "OrderPersistence");

        await Assert
            .That(source)
            .Contains("""new string[] { "id", "customer_id", "referrer_customer" },""");

        await Assert.That(source).DoesNotContain("EntityReference");
    }

    [Test]
    public async Task AssociationsListOneEdgeForEachReferenceInDeclarationOrder()
    {
        var source = Persistence(Mappings, OrderMapping, "OrderPersistence");

        await Assert
            .That(source)
            .Contains(
                "private static readonly global::Torpor.Sessions.Associations.EntityAssociations CachedAssociations =\n"
                    + "        global::Torpor.Sessions.Associations.EntityAssociations.Create(\n"
                    + "            new global::Torpor.Sessions.Associations.ManyToOneEdge[] { "
                    + "new global::Torpor.Sessions.Associations.ManyToOneEdge(typeof(global::Shop.Customer), \"customer_id\"), "
                    + "new global::Torpor.Sessions.Associations.ManyToOneEdge(typeof(global::Shop.Customer), \"referrer_customer\") });"
            );

        await Assert.That(source).Contains(".Associations => CachedAssociations;");
    }

    [Test]
    public async Task ForeignKeyColumnDefaultsToTheMemberInSnakeCaseWithIdSuffix()
    {
        var source = Persistence(Mappings, OrderMapping, "OrderPersistence");

        await Assert.That(source).Contains("\"customer_id\"");
        await Assert.That(source).DoesNotContain("\"referrer_id\"");
    }

    [Test]
    public async Task ForeignKeyIsConvertedByTheTargetsIdentifierMapping()
    {
        var source = Persistence(Mappings, OrderMapping, "OrderPersistence");

        await Assert
            .That(source)
            .Contains(
                "FromProvider<global::Shop.Persistence.CustomerIdConverter, global::Shop.CustomerId, global::System.Guid>"
            );

        await Assert
            .That(source)
            .Contains(
                "ToProvider<global::Shop.Persistence.CustomerIdConverter, global::Shop.CustomerId, global::System.Guid>"
            );
    }

    [Test]
    public async Task SnapshotHoldsTheNullableKeyNotTheEntity()
    {
        var source = Persistence(Mappings, OrderMapping, "OrderPersistence");

        await Assert.That(source).Contains("public global::Shop.CustomerId? Customer { get; }");
        await Assert.That(source).Contains("EqualityComparer<global::Shop.CustomerId?>.Default");
    }

    [Test]
    public async Task NotNullReferenceRejectsNullAtHydrationAndBeforeWrite()
    {
        var source = Persistence(Mappings, OrderMapping, "OrderPersistence");

        await Assert
            .That(source)
            .Contains(
                "Column customer_id of orders is NULL but field _customer (Shop.Customer) is not nullable"
            );

        await Assert
            .That(source)
            .Contains(
                "Column customer_id of orders cannot be written: field _customer (Shop.Customer) is null but not nullable"
            );
    }

    [Test]
    public async Task NullableReferenceReadsNullAsAnEmptyReferenceAndWritesNull()
    {
        var source = Persistence(Mappings, OrderMapping, "OrderPersistence");

        await Assert.That(source).DoesNotContain("Column referrer_customer of orders is NULL");
        await Assert.That(source).Contains("sink.AddNull<global::System.Guid>()");
    }

    [Test]
    public async Task AttachesTheLoaderOfEachReferenceByDeclarationIndex()
    {
        var source = Persistence(Mappings, OrderMapping, "OrderPersistence");

        await Assert
            .That(source)
            .Contains("loaders.Reference<global::Shop.Customer, global::Shop.CustomerId>(0)");

        await Assert
            .That(source)
            .Contains("loaders.Reference<global::Shop.Customer, global::Shop.CustomerId>(1)");
    }

    [Test]
    public async Task EntityWithoutReferencesStillImplementsAnEmptyAttachAndHasNoAssociations()
    {
        var source = Persistence(Mappings, OrderMapping, "CustomerPersistence");

        await Assert.That(source).Contains("AttachLoaders(global::Shop.Customer entity,");
        await Assert.That(source).DoesNotContain("loaders.Reference<");
        await Assert.That(source).DoesNotContain("CachedAssociations");
        await Assert.That(source).DoesNotContain("ManyToOneEdge");

        await Assert
            .That(source)
            .Contains(
                ".Associations => global::Torpor.Sessions.Associations.EntityAssociations.None;"
            );
    }

    [Test]
    public async Task ADomainWhoseRootNamespaceDiffersFromItsAssemblyNameIsFound()
    {
        const string domainSource = """
            using System;
            using Acme.Domain.LazyLoading;

            namespace Shop;

            public sealed class Customer
            {
                private Guid _id;
            }

            public sealed class Order
            {
                private Guid _id;
                private LazyRef<Customer, Guid> _customer;
            }
            """;

        const string mappings = """
            using System;
            using Torpor.Mapping;

            namespace Shop.Persistence;

            public sealed class CustomerMapping : ClassMapping<Customer>
            {
                public CustomerMapping()
                {
                    Table("customers");
                    Id<Guid>("_id");
                }
            }

            public sealed class OrderMapping : ClassMapping<Order>
            {
                public OrderMapping()
                {
                    Table("orders");
                    Id<Guid>("_id");
                    ManyToOne<Customer, Guid>("_customer");
                }
            }
            """;

        // The assembly is Shop; the build property RootNamespace, as MSBuild hands it over, is Acme.Domain.
        var (generated, _) = LazyRefHarness.Generate("Shop", "Acme.Domain", domainSource);

        var domain = MetadataReference.CreateFromImage(
            GeneratorHarness.Emit(
                generated,
                new EmitOptions(metadataOnly: true, includePrivateMembers: false)
            )
        );

        var compilation = GeneratorHarness.CompilationAgainst(domain, mappings);

        var driver = GeneratorHarness
            .Driver()
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);

        var source = driver
            .GetRunResult()
            .Results.Single()
            .GeneratedSources.Single(generatedSource =>
                generatedSource.HintName.EndsWith(
                    "OrderMapping.g.cs",
                    System.StringComparison.Ordinal
                )
            )
            .SourceText.ToString();

        await Assert.That(driver.GetRunResult().Diagnostics).IsEmpty();
        await Assert.That(Problems(output)).IsEmpty();

        await Assert
            .That(source)
            .Contains(
                "global::Acme.Domain.LazyLoading.LazyRef<global::Shop.Customer, global::System.Guid>"
            );
    }

    [Test]
    public async Task UnmappedTargetIsTorp0028()
    {
        var (run, _) = Run(OrderMapping);

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0028", "TORP0028"]);
    }

    [Test]
    public async Task TargetRejectedForItsOwnDiagnosticIsNotReportedAsUnmapped()
    {
        var withoutTable = Mappings.Replace("""Table("customers");""", "");

        var (run, _) = Run(withoutTable, OrderMapping);

        await Assert.That(Ids(run)).DoesNotContain("TORP0028");
        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0004"]);
    }

    [Test]
    public async Task IdentifierTypeOtherThanTheTargetsIsTorp0029()
    {
        var wrong = OrderMapping.Replace(
            """ManyToOne<Customer, CustomerId>("_customer");""",
            """ManyToOne<Customer, Guid>("_customer");"""
        );

        var (run, _) = Run(Mappings, wrong);

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0029"]);
    }

    [Test]
    public async Task DomainWithoutLazyRefIsTorp0030()
    {
        var domain = GeneratorHarness.CompileReferenceAssembly(
            "namespace Shop; public sealed class Customer { private System.Guid _id; } public sealed class Order { private System.Guid _id; }",
            withLazyRef: false
        );

        var compilation = GeneratorHarness.CompilationAgainst(domain, Mappings, OrderMapping);
        var run = GeneratorHarness.Driver().RunGenerators(compilation).GetRunResult();

        await Assert.That(Ids(run)).Contains("TORP0030");
    }

    [Test]
    public async Task SeveralLazyRefsInOneDomainAreTorp0030()
    {
        var twice =
            Domain
            + """

                namespace Shop.Other.LazyLoading
                {
                    public struct LazyRef<T, TId> { }
                }
                """;

        var (run, _) = Run(twice, Mappings, OrderMapping);

        await Assert.That(Ids(run)).Contains("TORP0030");
    }

    [Test]
    public async Task EveryReferenceOfAnEntityUsesTheLazyRefOfItsOwnAssemblyThroughOneHolder()
    {
        // The reference assembly of the domain hides the private fields of its classes, so a field
        // holding another assembly's LazyRef cannot be seen at build time: the accessors always
        // name the LazyRef of the entity's assembly, one holder per persistence, and Verify() probes
        // each field's real type at startup.
        var foreign = LazyRefHarness.Generate("Foreign", null, "namespace Foreign;").Output;

        var foreignReference = MetadataReference.CreateFromImage(
            GeneratorHarness.Emit(
                foreign,
                new EmitOptions(metadataOnly: true, includePrivateMembers: false)
            )
        );

        var domain = GeneratorHarness.CompileReferenceAssembly(
            Domain.Replace(
                "private LazyRef<Customer, CustomerId> _referrer;",
                "private Foreign.LazyLoading.LazyRef<Customer, CustomerId> _referrer;"
            ),
            references: foreignReference
        );

        var compilation = GeneratorHarness.CompilationAgainst(domain, Mappings, OrderMapping);
        var run = GeneratorHarness.Driver().RunGenerators(compilation).GetRunResult();

        var source = run
            .GeneratedTrees.Single(tree => tree.FilePath.Contains("OrderMapping.g.cs"))
            .ToString();

        await Assert.That(Ids(run)).IsEmpty();
        await Assert.That(Count(source, "public static class LazyRefState<")).IsEqualTo(1);
        await Assert.That(source).DoesNotContain("Foreign.LazyLoading");

        await Assert
            .That(source)
            .Contains(
                "ref global::Shop.LazyLoading.LazyRef<global::Shop.Customer, global::Shop.CustomerId> Referrer("
            );

        await Assert.That(source).Contains("ProbeField(problems, \"field _referrer");
    }

    [Test]
    public async Task LazyRefWithAnotherLayoutIsTorp0030()
    {
        var other =
            Domain.Replace("using Shop.LazyLoading;", "using Shop.LazyLoading;")
            + """

                namespace Shop.Foreign.LazyLoading
                {
                }
                """;

        var domain = GeneratorHarness.CompileReferenceAssembly(
            """
            namespace Shop.LazyLoading
            {
                public struct LazyRef<T, TId> where T : class { private T? _value; public TId Id => default!; }
            }
            namespace Shop
            {
                public sealed class Customer { private System.Guid _id; }
                public sealed class Order { private System.Guid _id; }
            }
            """,
            withLazyRef: false
        );

        var compilation = GeneratorHarness.CompilationAgainst(
            domain,
            Mappings
                .Replace("CustomerId", "System.Guid")
                .Replace("public static System.Guid FromProvider(Guid value) => new(value);", ""),
            OrderMapping.Replace("CustomerId", "System.Guid")
        );

        var run = GeneratorHarness.Driver().RunGenerators(compilation).GetRunResult();

        await Assert.That(other).IsNotNull();
        await Assert.That(Ids(run)).Contains("TORP0030");
    }

    [Test]
    public async Task SelfReferenceIsTorp0031()
    {
        const string mapping = """
            using System;
            using Shop;
            using Torpor.Mapping;

            namespace Shop.Persistence;

            public sealed class CategoryMapping : ClassMapping<Category>
            {
                public CategoryMapping()
                {
                    Table("categories");
                    Id<Guid>("_id");
                    ManyToOne<Category?, Guid>("_parent");
                }
            }
            """;

        var (run, _) = Run(mapping);

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0031"]);
    }

    /// <summary>
    /// The workaround ADR-0008 gives for TORP0031: the self-referencing key as a plain nullable
    /// field. To the generator it is a scalar column like any other, so nothing is reported.
    /// </summary>
    [Test]
    [Arguments("""Field<Guid?>("_parentId");""")]
    [Arguments("""Field<Guid?>("_parentId").Column("parent_category_id");""")]
    public async Task ASelfReferencingKeyMappedAsAPlainFieldReportsNothing(string parent)
    {
        var mapping = $$"""
            using System;
            using Shop;
            using Torpor.Mapping;

            namespace Shop.Persistence;

            public sealed class CategoryMapping : ClassMapping<Category>
            {
                public CategoryMapping()
                {
                    Table("categories");
                    Id<Guid>("_id");
                    {{parent}}
                }
            }
            """;

        var (run, output) = Run(mapping);

        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert.That(Problems(output)).IsEmpty();

        // No association either: the persistence declares no reference edge to order writes by.
        var persistence = run
            .GeneratedTrees.Single(tree => tree.FilePath.Contains("CategoryMapping.g.cs"))
            .ToString();

        await Assert.That(persistence).DoesNotContain("ManyToOneEdge(");
    }

    [Test]
    public async Task CycleBetweenTwoEntitiesIsReportedOnBothReferences()
    {
        const string mapping = """
            using System;
            using Shop;
            using Torpor.Mapping;

            namespace Shop.Persistence;

            public sealed class RegionMapping : ClassMapping<Region>
            {
                public RegionMapping()
                {
                    Table("regions");
                    Id<Guid>("_id");
                    ManyToOne<Country, Guid>("_country");
                }
            }

            public sealed class CountryMapping : ClassMapping<Country>
            {
                public CountryMapping()
                {
                    Table("countries");
                    Id<Guid>("_id");
                    ManyToOne<Region?, Guid>("_capital");
                }
            }
            """;

        var (run, _) = Run(mapping);

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0031", "TORP0031"]);
    }

    [Test]
    public async Task ObliviousTargetIsTorp0020AndStillGenerates()
    {
        var oblivious =
            "#nullable disable\n"
            + OrderMapping
                .Replace("Customer?", "Customer")
                .Replace("Customer, CustomerId", "Customer, CustomerId");

        var (run, output) = Run(Mappings, oblivious);

        await Assert.That(Ids(run).Distinct()).IsEquivalentTo(["TORP0020"]);

        await Assert
            .That(Problems(output).Where(problem => !problem.Contains("TORP0020")))
            .IsEmpty();
    }

    [Test]
    public async Task InaccessibleTargetIsTorp0017()
    {
        var hidden = OrderMapping
            .Replace(
                "public sealed class OrderMapping",
                "file sealed class Hidden { }\npublic sealed class OrderMapping"
            )
            .Replace(
                """ManyToOne<Customer?, CustomerId>("_referrer").Column("referrer_customer");""",
                """ManyToOne<Hidden, CustomerId>("_referrer");"""
            );

        var (run, _) = Run(Mappings, hidden);

        await Assert.That(Ids(run)).Contains("TORP0017");
    }

    [Test]
    public async Task AccessorNamesOfAReferenceCannotCollideWithAnotherMember()
    {
        var colliding = OrderMapping.Replace(
            """ManyToOne<Customer?, CustomerId>("_referrer").Column("referrer_customer");""",
            """Field<int>("_customerKey");"""
        );

        var (run, _) = Run(Mappings, colliding);

        await Assert.That(Ids(run)).Contains("TORP0008");
    }

    [Test]
    public async Task UnrelatedEditReusesTheResolvedMappings()
    {
        var domain = GeneratorHarness.CompileReferenceAssembly(Domain);
        var compilation = GeneratorHarness.CompilationAgainst(domain, Mappings, OrderMapping);

        var edited = compilation.AddSyntaxTrees(
            CSharpSyntaxTree.ParseText("namespace Other; public sealed class Unrelated { }")
        );

        var driver = GeneratorHarness.Driver().RunGenerators(compilation);
        var result = driver.RunGenerators(edited).GetRunResult();

        var reasons = result
            .Results.Single()
            .TrackedSteps[Torpor.Generators.Mapping.MappingGenerator.ResolveStep]
            .SelectMany(step => step.Outputs)
            .Select(output => output.Reason)
            .ToList();

        await Assert.That(reasons).IsNotEmpty();

        await Assert
            .That(
                reasons.All(reason =>
                    reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged
                )
            )
            .IsTrue();
    }

    private static (GeneratorDriverRunResult Run, Compilation Output) Run(params string[] sources)
    {
        var domain = GeneratorHarness.CompileReferenceAssembly(Domain);

        var driver = GeneratorHarness
            .Driver()
            .RunGeneratorsAndUpdateCompilation(
                GeneratorHarness.CompilationAgainst(
                    domain,
                    sources.Where(source => source != Domain).ToArray()
                ),
                out var output,
                out _
            );

        return (driver.GetRunResult(), output);
    }

    private static string Persistence(string mappings, string order, string type)
    {
        var (run, _) = Run(mappings, order);

        return run
            .GeneratedTrees.Single(tree =>
                tree.FilePath.Contains(type.Replace("Persistence", "Mapping") + ".g.cs")
            )
            .ToString();
    }

    private static int Count(string text, string part) => text.Split(part).Length - 1;

    private static List<string> Ids(GeneratorDriverRunResult run) =>
        [.. run.Diagnostics.Select(diagnostic => diagnostic.Id).OrderBy(id => id)];

    private static List<string> Problems(Compilation output) =>
        [
            .. output
                .GetDiagnostics()
                .Where(diagnostic => diagnostic.Severity >= DiagnosticSeverity.Warning)
                .Select(diagnostic => diagnostic.ToString()),
        ];
}
