using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using TUnit.Assertions.Enums;

namespace Torpor.Generators.Tests.Mapping;

/// <summary>
/// <c>ManyToOne</c> (ADR-0008): the foreign key column, its nullability, the diagnostics
/// TORP0028 to TORP0031 and the code generated for a reference.
/// </summary>
public sealed class ReferenceMappingTests
{
    private const string Domain = """
        using System;
        using Shop.Kernel;

        namespace Shop;

        public readonly record struct CustomerId(Guid Value);

        public sealed class Customer
        {
            private CustomerId _id;
        }

        public sealed class Order
        {
            private Guid _id;
            private Reference<Customer, CustomerId> _customer;
            private Reference<Customer, CustomerId> _referrer;
        }

        public sealed class Category
        {
            private Guid _id;
            private Reference<Category, Guid> _parent;
        }

        public sealed class Region
        {
            private Guid _id;
            private Reference<Country, Guid> _country;
        }

        public sealed class Country
        {
            private Guid _id;
            private Reference<Region, Guid> _capital;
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
                    + "global::Torpor.Sessions.Associations.ManyToOneEdge.Reference(typeof(global::Shop.Customer), \"customer_id\", "
                    + "global::Torpor.Sessions.Associations.ReferenceField.For<global::Shop.Order, global::Shop.Customer, global::Shop.CustomerId>("
                    + "Accessors.CustomerReadKey, Accessors.CustomerWriteTarget)), "
                    + "global::Torpor.Sessions.Associations.ManyToOneEdge.Reference(typeof(global::Shop.Customer), \"referrer_customer\", "
                    + "global::Torpor.Sessions.Associations.ReferenceField.For<global::Shop.Order, global::Shop.Customer, global::Shop.CustomerId>("
                    + "Accessors.ReferrerReadKey, Accessors.ReferrerWriteTarget)) });"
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
                "__FromProvider<global::Shop.Persistence.CustomerIdConverter, global::Shop.CustomerId, global::System.Guid>"
            );

        await Assert
            .That(source)
            .Contains(
                "__ToProvider<global::Shop.Persistence.CustomerIdConverter, global::Shop.CustomerId, global::System.Guid>"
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
    public async Task HydrationWritesAKeyOnlyStateThroughTheConstructorsAndNothingForNull()
    {
        var source = Persistence(Mappings, OrderMapping, "OrderPersistence");

        const string reference =
            "global::Shop.Kernel.Reference<global::Shop.Customer, global::Shop.CustomerId>";
        const string unloaded = "global::Shop.Kernel.Unloaded<global::Shop.CustomerId>";

        // NOT NULL: the key is the state; nullable: a NULL column leaves the field as it is (no target).
        await Assert
            .That(source)
            .Contains($"Accessors.Customer(entity) = new {reference}(new {unloaded}(key");

        await Assert.That(source).Contains("if (key");
        await Assert
            .That(source)
            .Contains($"Accessors.Referrer(entity) = new {reference}(new {unloaded}(present");
    }

    [Test]
    public async Task TheGeneratedCodeNamesNoPrivateMemberOfTheReferenceTypeAndNoLoader()
    {
        var source = Persistence(Mappings, OrderMapping, "OrderPersistence");

        await Assert.That(source).DoesNotContain("LazyRef");
        await Assert.That(source).DoesNotContain("_hasKey");
        await Assert.That(source).DoesNotContain("_target");
        await Assert.That(source).DoesNotContain("loaders.Reference<");
        await Assert.That(source).DoesNotContain(".Value");
    }

    [Test]
    public async Task TheWrittenKeyOfALoadedStateIsTheTargetsMappedIdentifierNotAMemberOfTheKernel()
    {
        var source = Persistence(Mappings, OrderMapping, "OrderPersistence");

        await Assert
            .That(source)
            .Contains(
                "if (reference.TryGetValue(out global::Shop.Kernel.Loaded<global::Shop.Customer> loaded))"
            );

        await Assert.That(source).Contains("return CustomerTargetId(loaded.Target);");

        await Assert
            .That(source)
            .Contains(
                "reference.TryGetValue(out global::Shop.Kernel.Unloaded<global::Shop.CustomerId> unloaded) ? unloaded.Key"
            );

        await Assert.That(source).DoesNotContain("WrittenKey");
    }

    [Test]
    public async Task TheProbeRunsOncePerReferenceTypeAndMappingAndBuildsItsTargetThroughTheTargetsPersistence()
    {
        var source = Persistence(Mappings, OrderMapping, "OrderPersistence");

        // _customer and _referrer are both Reference<Customer, CustomerId>: one probe, on the first.
        await Assert.That(Count(source, "ProbeReference(problems, ")).IsEqualTo(1);
        await Assert.That(source).DoesNotContain("ProbeTarget");

        var customer = Persistence(Mappings, OrderMapping, "CustomerPersistence");

        await Assert
            .That(customer)
            .Contains(
                "internal static global::Shop.Customer InstantiateForProbe() => Accessors.Instantiate();"
            );
    }

    [Test]
    public async Task VerifyProbesEachReferenceTypeWithABuiltTargetAndKey()
    {
        var source = Persistence(Mappings, OrderMapping, "OrderPersistence");

        await Assert
            .That(source)
            .Contains("ProbeReference(problems, \"reference type of field _customer");
        await Assert
            .That(source)
            .Contains(
                "target = global::Shop.Persistence.CustomerPersistence.InstantiateForProbe();"
            );

        // A value-type key is default: no converter runs, so a value object that validates is not invoked.
        await Assert.That(source).Contains("key = default(global::Shop.CustomerId);");
        await Assert
            .That(source)
            .Contains("TryGetValue of the key-only state is true for a loaded reference");
        await Assert
            .That(source)
            .Contains("the loaded state does not read back the target it was built with");
    }

    [Test]
    public async Task EachReferenceGetsADescriptorAtItsEdgeIndexInTheAssociationsClass()
    {
        var (run, output) = Run(Mappings, OrderMapping);

        var associations = run
            .GeneratedTrees.Single(tree => tree.FilePath.Contains("OrderMapping.Associations"))
            .ToString();

        await Assert
            .That(associations)
            .Contains("ManyToOneAssociation<global::Shop.Order, global::Shop.Customer> Customer =");
        await Assert
            .That(associations)
            .Contains(".Generated(OrderPersistence.CriteriaShape, 0, \"Customer\");");
        await Assert
            .That(associations)
            .Contains(".Generated(OrderPersistence.CriteriaShape, 1, \"Referrer\");");
        await Assert.That(Problems(output)).IsEmpty();
    }

    [Test]
    public async Task AnEntityWithNeitherAReferenceNorACollectionGetsNoAssociationsClassAndItsNameIsFree()
    {
        var conflicting =
            "namespace Shop.Persistence; internal sealed class CustomerAssociations { }";

        var (run, _) = Run(Mappings, OrderMapping, conflicting);

        await Assert
            .That(
                run.GeneratedTrees.Any(tree =>
                    tree.FilePath.Contains("CustomerMapping.Associations")
                )
            )
            .IsFalse();
        await Assert.That(Ids(run)).IsEmpty();
    }

    [Test]
    public async Task EachReferenceWritesItsOwnerFieldThroughTwoStaticMethodsOverItsAccessor()
    {
        var source = Persistence(Mappings, OrderMapping, "OrderPersistence");

        await Assert
            .That(source)
            .Contains(
                "public static bool CustomerReadKey(global::Shop.Order entity, [global::System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out global::Shop.CustomerId key)"
            );

        await Assert
            .That(source)
            .Contains(
                "public static void CustomerWriteTarget(global::Shop.Order entity, global::Shop.Customer target) =>"
            );

        await Assert
            .That(source)
            .Contains(
                "Customer(entity) = new global::Shop.Kernel.Reference<global::Shop.Customer, global::Shop.CustomerId>(new global::Shop.Kernel.Loaded<global::Shop.Customer>(target));"
            );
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
    public async Task UnmappedTargetIsTorp0028()
    {
        var (run, _) = Run(OrderMapping);

        await Assert
            .That(Ids(run))
            .IsEquivalentTo(["TORP0028", "TORP0028"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task TargetRejectedForItsOwnDiagnosticIsNotReportedAsUnmapped()
    {
        var withoutTable = Mappings.Replace("""Table("customers");""", "");

        var (run, _) = Run(withoutTable, OrderMapping);

        await Assert.That(Ids(run)).DoesNotContain("TORP0028");
        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0004"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task IdentifierTypeOtherThanTheTargetsIsTorp0029()
    {
        var wrong = OrderMapping.Replace(
            """ManyToOne<Customer, CustomerId>("_customer");""",
            """ManyToOne<Customer, Guid>("_customer");"""
        );

        var (run, _) = Run(Mappings, wrong);

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0029"], CollectionOrdering.Matching);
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

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0031"], CollectionOrdering.Matching);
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

        await Assert
            .That(Ids(run))
            .IsEquivalentTo(["TORP0031", "TORP0031"], CollectionOrdering.Matching);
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

        await Assert
            .That(Ids(run).Distinct())
            .IsEquivalentTo(["TORP0020"], CollectionOrdering.Matching);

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
            .TrackedSteps[Torpor.Generators.Mapping.MappingPipeline.ResolveStep]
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
