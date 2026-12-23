namespace Torpor.Generators.Tests.Contexts;

/// <summary>A payment hierarchy, its mappings and the owners of its rows, for the context tests.</summary>
internal static class HierarchyContextSources
{
    public const string Domain = """
        #pragma warning disable CS0169, CS0414, CS0649

        using System;
        using System.Collections.Generic;

        namespace Shop;

        public abstract class Payment
        {
            private Guid _id;
            private int _version;
            private long _amount;
        }

        public class CardPayment : Payment
        {
            private string _lastFour = "";
            private IList<Refund> _refunds = [];
        }

        public sealed class CreditCardPayment : CardPayment
        {
            private int _installments;
        }

        public sealed class WirePayment : Payment
        {
            private string _iban = "";
        }

        public abstract class VoucherPayment : Payment { }

        public sealed class Refund
        {
            private Guid _id;
        }

        public sealed class Wallet
        {
            private Guid _id;
            private IList<Payment> _payments = [];
            private IList<CardPayment> _cards = [];
            private IList<WirePayment> _wires = [];
        }
        """;

    private const string Mappings = """
        using System;
        using Torpor.Mapping;

        namespace Shop.Persistence;

        public sealed class PaymentMapping : ClassMapping<Payment>
        {
            public PaymentMapping()
            {
                Table("payments");
                Id<Guid>("_id");
                Version<int>("_version");
                Discriminator<string>("kind");
                Field<long>("_amount");
            }
        }

        public sealed class CardPaymentMapping : SubclassMapping<CardPayment>
        {
            public CardPaymentMapping()
            {
                DiscriminatorValue("card");
                Field<string>("_lastFour").Column("last_four");
                Bag<Refund>("_refunds").Table("refunds").Key("payment_id").Component(refund => { });
            }
        }

        public sealed class CreditCardPaymentMapping : SubclassMapping<CreditCardPayment>
        {
            public CreditCardPaymentMapping()
            {
                DiscriminatorValue("credit");
                Field<int>("_installments");
            }
        }

        public sealed class WirePaymentMapping : SubclassMapping<WirePayment>
        {
            public WirePaymentMapping()
            {
                DiscriminatorValue("wire");
                Field<string>("_iban");
            }
        }
        """;

    /// <summary>Every type of the hierarchy that has rows, each an aggregate of one context.</summary>
    public const string Ledger = """
        using Torpor.Contexts;

        namespace Shop.Persistence;

        [Aggregate(typeof(Payment))]
        [Aggregate(typeof(CardPayment))]
        [Aggregate(typeof(CreditCardPayment))]
        [Aggregate(typeof(WirePayment))]
        public sealed partial class Ledger;
        """;

    /// <summary>
    /// The mappings of the hierarchy and of its wallet, whose one collection is given as the body of
    /// the wallet's mapping.
    /// </summary>
    public static string MappingsWith(string wallet) =>
        $$"""
        {{Mappings.Replace(
            "Bag<Refund>(\"_refunds\").Table(\"refunds\").Key(\"payment_id\").Component(refund => { });\n",
            ""
        )}}

        public sealed class RefundMapping : ClassMapping<Refund>
        {
            public RefundMapping()
            {
                Table("refunds");
                Id<Guid>("_id");
            }
        }

        public sealed class WalletMapping : ClassMapping<Wallet>
        {
            public WalletMapping()
            {
                Table("wallets");
                Id<Guid>("_id");
                {{wallet}}
            }
        }
        """;
}
