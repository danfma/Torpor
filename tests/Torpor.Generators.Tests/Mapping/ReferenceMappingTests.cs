using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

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
    public async Task ShapeListsTheReferencesWithTheirOrdinalAndNullability()
    {
        var source = Persistence(Mappings, OrderMapping, "OrderPersistence");

        await Assert
            .That(source)
            .Contains("""new string[] { "id", "customer_id", "referrer_customer" }""");
        await Assert
            .That(source)
            .Contains(
                "new global::Torpor.Sql.EntityReference(typeof(global::Shop.Customer), 1, false)"
            );
        await Assert
            .That(source)
            .Contains(
                "new global::Torpor.Sql.EntityReference(typeof(global::Shop.Customer), 2, true)"
            );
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
            .Contains("loaders.For<global::Shop.Customer, global::Shop.CustomerId>(0)");
        await Assert
            .That(source)
            .Contains("loaders.For<global::Shop.Customer, global::Shop.CustomerId>(1)");
    }

    [Test]
    public async Task EntityWithoutReferencesAttachesNothing()
    {
        var source = Persistence(Mappings, OrderMapping, "CustomerPersistence");

        await Assert.That(source).DoesNotContain("loaders.For<");
        await Assert.That(source).DoesNotContain("EntityReference");
    }

    [Test]
    public async Task UnmappedTargetIsTorp0028()
    {
        var (run, _) = Run(OrderMapping);

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0028", "TORP0028"]);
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
                tree.FilePath.Contains(type.Replace("Persistence", "Mapping"))
            )
            .ToString();
    }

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
