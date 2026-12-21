using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using TUnit.Assertions.Enums;

namespace Torpor.Generators.Tests.Mapping;

/// <summary>
/// <c>ManyToOne(...).KeyOnly()</c> (ADR-0022, Decision 3): the member is the key alone, so no reference
/// type is needed, the edge still ranks the flush, no association descriptor can name it, and a
/// collection's <c>Inverse</c> may.
/// </summary>
public sealed class KeyOnlyMappingTests
{
    private const string Domain = """
        using System;
        using System.Collections.Generic;
        using Shop.Kernel;

        namespace Shop;

        public readonly record struct CustomerId(Guid Value);

        public sealed class Customer
        {
            private CustomerId _id;
            private IList<Order> _orders = new List<Order>();
        }

        public sealed class Order
        {
            private Guid _id;
            private CustomerId? _customerId;
            private CustomerId _billingId;
            private Reference<Customer, CustomerId> _referrer;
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
                OneToMany<Order>("_orders").Inverse("_customerId");
            }
        }

        public sealed class OrderMapping : ClassMapping<Order>
        {
            public OrderMapping()
            {
                Table("orders");
                Id<Guid>("_id");
                ManyToOne<Customer?, CustomerId>("_customerId").KeyOnly().Column("customer_id");
                ManyToOne<Customer, CustomerId>("_billingId").KeyOnly().Column("billing_customer_id");
                ManyToOne<Customer?, CustomerId>("_referrer");
            }
        }
        """;

    [Test]
    public async Task AKeyOnlyMemberGeneratesCodeThatCompiles()
    {
        var (run, output) = Run(Domain, Mappings);

        await Assert.That(Ids(run)).IsEmpty();
        await Assert.That(string.Join("\n", Errors(output))).IsEmpty();
    }

    [Test]
    public async Task AKeyOnlyMemberNeedsNoReferenceType()
    {
        var mappings = WithoutTheFullReference();

        var domain = GeneratorHarness.CompileReferenceAssembly(Domain);

        var run = GeneratorHarness
            .Driver()
            .RunGenerators(GeneratorHarness.CompilationDeclaring(domain, null, mappings))
            .GetRunResult();

        await Assert.That(Ids(run)).IsEmpty();
    }

    [Test]
    public async Task AFullReferenceStillNeedsOneWhenAKeyOnlyMemberIsBesideIt()
    {
        var domain = GeneratorHarness.CompileReferenceAssembly(Domain);

        var run = GeneratorHarness
            .Driver()
            .RunGenerators(GeneratorHarness.CompilationDeclaring(domain, null, Mappings))
            .GetRunResult();

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0068"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task HydrationWritesTheKeyIntoTheFieldAndTheWrittenKeyIsTheField()
    {
        var order = Persistence("OrderMapping");

        await Assert
            .That(order)
            .Contains(
                "public static extern ref global::Shop.CustomerId? CustomerId(global::Shop.Order entity);"
            );

        await Assert
            .That(order)
            .Contains(
                "public static extern ref global::Shop.CustomerId BillingId(global::Shop.Order entity);"
            );

        await Assert.That(order).Contains("Accessors.CustomerId(entity) = key");
        await Assert.That(order).Contains("Accessors.BillingId(entity) = key");
        await Assert.That(order).DoesNotContain("CustomerIdProbeTarget");
        await Assert.That(order).DoesNotContain("BillingIdReadKey");
    }

    [Test]
    public async Task TheEdgeIsKeyOnlyAndStillRanksTheFlushInDeclarationOrder()
    {
        var order = Persistence("OrderMapping");

        await Assert
            .That(order)
            .Contains(
                "global::Torpor.Sessions.Associations.ManyToOneEdge.KeyOnly(typeof(global::Shop.Customer), \"customer_id\"), "
                    + "global::Torpor.Sessions.Associations.ManyToOneEdge.KeyOnly(typeof(global::Shop.Customer), \"billing_customer_id\"), "
                    + "global::Torpor.Sessions.Associations.ManyToOneEdge.Reference(typeof(global::Shop.Customer), \"referrer_id\""
            );
    }

    [Test]
    public async Task NoDescriptorNamesAKeyOnlyMemberAndTheFullReferenceKeepsItsEdgeIndex()
    {
        var (run, _) = Run(Domain, Mappings);

        var associations = run
            .GeneratedTrees.Single(tree => tree.FilePath.Contains("OrderMapping.Associations"))
            .ToString();

        await Assert.That(associations).DoesNotContain("CustomerId =");
        await Assert.That(associations).DoesNotContain("BillingId =");
        await Assert
            .That(associations)
            .Contains(".Generated(OrderPersistence.CriteriaShape, 2, \"Referrer\");");
    }

    [Test]
    public async Task AnEntityWithOnlyKeyOnlyMembersGetsNoAssociationsClass()
    {
        var mappings = WithoutTheFullReference();

        var domain = GeneratorHarness.CompileReferenceAssembly(Domain);

        var run = GeneratorHarness
            .Driver()
            .RunGenerators(GeneratorHarness.CompilationDeclaring(domain, null, mappings))
            .GetRunResult();

        await Assert
            .That(
                run.GeneratedTrees.Any(tree => tree.FilePath.Contains("OrderMapping.Associations"))
            )
            .IsFalse();
    }

    [Test]
    public async Task ACollectionsInverseMayNameAKeyOnlyMemberAndReadsItsKeyForTheSetBothSidesCheck()
    {
        var customer = Persistence("CustomerMapping");

        await Assert
            .That(customer)
            .Contains(
                "public static extern ref global::Shop.CustomerId? OrdersInverse(global::Shop.Order child);"
            );

        await Assert
            .That(customer)
            .Contains(
                "return key is { } present ? new global::Torpor.Sessions.Collections.BackReference<global::Shop.CustomerId>(present) : default;"
            );
    }

    [Test]
    public async Task ATargetThatDoesNotImplementTheKernelsInterfaceReportsNoTorp0070ForAKeyOnlyMember()
    {
        var domain = """
            using System;
            using Shop.Kernel;

            namespace Shop;

            public sealed class Customer { private Guid _id; }

            public sealed class Order { private Guid _id; private Guid _customerId; }
            """;

        var mappings = """
            using System;
            using Shop;
            using Torpor.Mapping;

            namespace Shop.Persistence;

            public sealed class CustomerMapping : ClassMapping<Customer>
            {
                public CustomerMapping() { Table("customers"); Id<Guid>("_id"); }
            }

            public sealed class OrderMapping : ClassMapping<Order>
            {
                public OrderMapping()
                {
                    Table("orders");
                    Id<Guid>("_id");
                    ManyToOne<Customer, Guid>("_customerId").KeyOnly();
                }
            }
            """;

        var reference = GeneratorHarness.CompileReferenceAssembly(
            domain,
            ShopKernel.Documented + ShopKernel.UnionPolyfill
        );

        var run = GeneratorHarness
            .Driver()
            .RunGenerators(GeneratorHarness.CompilationAgainst(reference, mappings))
            .GetRunResult();

        await Assert.That(Ids(run)).IsEmpty();
    }

    [Test]
    public async Task VerifyNamesAKeyOnlyFieldOfTheWrongType()
    {
        var wrong = Domain.Replace("private CustomerId? _customerId;", "private Guid _customerId;");
        var reference = GeneratorHarness.CompileReferenceAssembly(Domain);

        GeneratorHarness
            .Driver()
            .RunGeneratorsAndUpdateCompilation(
                GeneratorHarness.CompilationAgainst(reference, Mappings),
                out var generated,
                out _
            );

        var problems = PersistenceVerification.Problems(
            GeneratorHarness.CompileDomainAssembly(wrong),
            GeneratorHarness.Emit(generated)
        );

        await Assert
            .That(problems)
            .Contains(
                "field _customerId (Shop.CustomerId?), the key-only member of the reference to Shop.Customer not found"
            );
    }

    private static string WithoutTheFullReference() =>
        string.Join(
            "\n",
            Mappings
                .Split('\n')
                .Where(line => !line.Contains("\"_referrer\"", System.StringComparison.Ordinal))
        );

    private static string Persistence(string mapping)
    {
        var (run, _) = Run(Domain, Mappings);

        return run
            .GeneratedTrees.Single(tree => tree.FilePath.Contains(mapping + ".g.cs"))
            .ToString();
    }

    private static (GeneratorDriverRunResult Run, Compilation Output) Run(
        string domain,
        string mappings
    )
    {
        var reference = GeneratorHarness.CompileReferenceAssembly(domain);

        var driver = GeneratorHarness
            .Driver()
            .RunGeneratorsAndUpdateCompilation(
                GeneratorHarness.CompilationAgainst(reference, mappings),
                out var output,
                out _
            );

        return (driver.GetRunResult(), output);
    }

    private static List<string> Ids(GeneratorDriverRunResult run) =>
        [.. run.Diagnostics.Select(diagnostic => diagnostic.Id).OrderBy(id => id)];

    private static List<string> Errors(Compilation output) =>
        [
            .. output
                .GetDiagnostics()
                .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                .Select(diagnostic => diagnostic.ToString()),
        ];
}
