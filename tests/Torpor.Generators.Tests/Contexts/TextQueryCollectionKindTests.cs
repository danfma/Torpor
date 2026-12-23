using System.Linq;
using System.Threading.Tasks;

namespace Torpor.Generators.Tests.Contexts;

/// <summary>Every kind of collection is a mapped member that <c>[Query]</c> says it cannot read.</summary>
public sealed class TextQueryCollectionKindTests
{
    private const string Domain = """
        using System;
        using System.Collections.Generic;

        namespace Shop;

        public sealed class Tag
        {
            private Guid _id;
        }

        public class Item
        {
            private Guid _id;
            private IList<string> _notes = [];
            private IList<Tag> _tags = [];
        }

        public sealed class Parcel : Item
        {
            private IList<string> _stamps = [];
        }

        public abstract class Payment
        {
            private Guid _id;
            private IList<string> _labels = [];
        }

        public class CardPayment : Payment
        {
            private IList<string> _reasons = [];
        }

        public sealed class CreditCardPayment : CardPayment { }
        """;

    private const string Mappings = """
        using System;
        using Torpor.Mapping;

        namespace Shop.Persistence;

        public sealed class TagMapping : ClassMapping<Tag>
        {
            public TagMapping()
            {
                Table("tags");
                Id<Guid>("_id");
            }
        }

        public sealed class ItemMapping : ClassMapping<Item>
        {
            public ItemMapping()
            {
                Table("items");
                Id<Guid>("_id");
                Bag<string>("_notes").Table("item_notes").Key("item_id").Element(e => e.Column("note"));
                ManyToMany<Tag>("_tags").Table("item_tags").Key("item_id").ManyToMany("tag_id");
            }
        }

        public sealed class PaymentMapping : ClassMapping<Payment>
        {
            public PaymentMapping()
            {
                Table("payments");
                Id<Guid>("_id");
                Discriminator<string>("kind");
                Bag<string>("_labels").Table("labels").Key("payment_id").Element(e => e.Column("label"));
            }
        }

        public sealed class CardPaymentMapping : SubclassMapping<CardPayment>
        {
            public CardPaymentMapping()
            {
                DiscriminatorValue("card");
                Bag<string>("_reasons").Table("reasons").Key("payment_id").Element(e => e.Column("reason"));
            }
        }

        public sealed class CreditCardPaymentMapping : SubclassMapping<CreditCardPayment>
        {
            public CreditCardPaymentMapping()
            {
                DiscriminatorValue("credit");
            }
        }
        """;

    [Test]
    [Arguments("Item", "Items", "Notes")]
    [Arguments("Item", "Items", "Tags")]
    [Arguments("CreditCardPayment", "CreditCardPayments", "Reasons")]
    [Arguments("CreditCardPayment", "CreditCardPayments", "Labels")]
    public async Task AQueryThatReadsACollectionSaysSo(string entity, string source, string member)
    {
        var (run, _) = ContextHarness.Run(
            Domain,
            Mappings,
            $$"""
            using System.Collections.Generic;
            using System.Threading.Tasks;
            using Torpor.Contexts;

            namespace Shop.Persistence;

            [Aggregate(typeof({{entity}}))]
            public sealed partial class Ledger
            {
                public partial class {{entity}}Repository
                {
                    [Query("from x in {{source}} where x.{{member}} == null select x")]
                    public partial ValueTask<IList<{{entity}}>> Find();
                }
            }
            """
        );

        await Assert
            .That(string.Join(",", run.Diagnostics.Select(d => d.Id)))
            .IsEqualTo("TORP0092");

        await Assert.That(run.Diagnostics.Single().ToString()).Contains("reads a collection");
    }
}
