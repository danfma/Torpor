using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using TUnit.Assertions.Enums;

namespace Torpor.Generators.Tests.Mapping;

/// <summary>
/// What a table-per-hierarchy mapping is refused for, never code left out in silence: TORP0167, for
/// columns nothing stores.
/// </summary>
public sealed class TphUnsupportedFeatureTests
{
    private const string Domain = """
        #pragma warning disable CS0169, CS0414, CS0649

        using System;
        using System.Collections.Generic;

        namespace Shop;

        public sealed class Customer
        {
            private Guid _id;
        }

        public class Payment
        {
            private Guid _id;
            private Customer _payer = null!;
            private IList<Line> _history = [];
        }

        public sealed class CardPayment : Payment
        {
            private Customer _issuer = null!;
            private IList<Line> _lines = [];
        }

        public sealed class Line
        {
            private Guid _id;
            private Payment _payment = null!;
        }

        public abstract class Voucher
        {
            private Guid _id;
        }

        public abstract class Coupon : Voucher
        {
            private string _campaign = "";
        }

        public sealed class Gift : Voucher { }
        """;

    [Test]
    public async Task ColumnsNoConcreteTypeStoresAreRefused()
    {
        const string mappings = """
            using System;
            using Shop;
            using Torpor.Mapping;

            namespace Shop.Persistence;

            public sealed class VoucherMapping : ClassMapping<Voucher>
            {
                public VoucherMapping()
                {
                    Table("vouchers");
                    Id<Guid>("_id");
                    Discriminator<string>("kind");
                }
            }

            public sealed class CouponMapping : SubclassMapping<Coupon>
            {
                public CouponMapping()
                {
                    Field<string>("_campaign");
                }
            }

            public sealed class GiftMapping : SubclassMapping<Gift>
            {
                public GiftMapping()
                {
                    DiscriminatorValue("gift");
                }
            }
            """;

        var run = Run(mappings);

        await Assert.That(run.Results.Single().Exception).IsNull();

        await Assert
            .That(run.Diagnostics.Select(diagnostic => diagnostic.Id))
            .IsEquivalentTo(["TORP0167"], CollectionOrdering.Any);

        await Assert.That(Messages(run)).Contains("Shop.Coupon");
        await Assert.That(run.GeneratedTrees).IsEmpty();
    }

    private static string Messages(GeneratorDriverRunResult run) =>
        string.Join("\n", run.Diagnostics.Select(diagnostic => diagnostic.ToString()));

    private static GeneratorDriverRunResult Run(string mappings)
    {
        var compilation = GeneratorHarness.CompilationAgainst(
            GeneratorHarness.CompileReferenceAssembly(Domain),
            mappings
        );

        return GeneratorHarness.Driver().RunGenerators(compilation).GetRunResult();
    }
}
