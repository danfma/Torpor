namespace Torpor.Generators.Tests.Contexts;

/// <summary>A small trading domain, its mappings and context declarations used by the context tests.</summary>
internal static class ContextSources
{
    public const string Domain = """
        using System;
        using System.Collections.Generic;
        using Shop.Kernel;

        namespace Shop;

        public enum OrderStatus
        {
            Draft,
            Placed,
        }

        public readonly record struct OrderNumber(string Value);

        public readonly record struct Money
        {
            public Money(decimal amount, string currency)
            {
                Amount = amount;
                Currency = currency;
            }

            public decimal Amount { get; }

            public string Currency { get; }
        }

        public sealed class Customer
        {
            private Guid _id;
            private string _name = "";
            private uint _rowVersion;
            private readonly IList<Attachment> _attachments = new List<Attachment>();
        }

        /// <summary>A child of two collections that own their children: a customer's, through its own reference, and an order's, which owns its key.</summary>
        public sealed class Attachment
        {
            private Guid _id;
            private Reference<Customer, Guid> _customer;
        }

        public sealed class Order
        {
            private Guid _id;
            private OrderNumber _number;
            private OrderStatus _status;
            private long _quantity;
            private decimal _weight;
            private int _priority;
            private string? _notes;
            private Money _total;
            private Reference<Customer, Guid> _customer;
            private readonly IList<OrderLine> _lines = new List<OrderLine>();
            private readonly IList<OrderEvent> _events = new List<OrderEvent>();
            private readonly IList<OrderRemark> _remarks = new List<OrderRemark>();
            private readonly IList<Attachment> _attachments = new List<Attachment>();
        }

        public sealed class OrderRemark
        {
            private Guid _id;
            private string _text = "";
        }

        public sealed class OrderLine
        {
            private Guid _id;
            private Reference<Order, Guid> _order;
            private string _orderid = "";
        }

        public sealed class OrderEvent
        {
            private Guid _id;
            private Reference<Order, Guid> _order;
        }

        public sealed class Person
        {
            private Guid _id;
        }
        """;

    public const string Mappings = """
        using System;
        using Shop;
        using Torpor.Conversion;
        using Torpor.Mapping;

        namespace Shop.Persistence;

        public sealed class OrderNumberConverter : IValueConverter<OrderNumber, string>
        {
            public static string ToProvider(OrderNumber value) => value.Value;

            public static OrderNumber FromProvider(string value) => new(value);
        }

        public sealed class OrderStatusConverter : IValueConverter<OrderStatus, string>
        {
            public static string ToProvider(OrderStatus value) => value.ToString();

            public static OrderStatus FromProvider(string value) => Enum.Parse<OrderStatus>(value);
        }

        public sealed class CustomerMapping : ClassMapping<Customer>
        {
            public CustomerMapping()
            {
                Table("customers");
                Id<Guid>("_id");
                Field<string>("_name");
                Version<uint>("_rowVersion").Column("xmin").Generated(VersionGeneration.Always);
                OneToMany<Attachment>("_attachments").Inverse("_customer").Cascade(Cascade.All | Cascade.DeleteOrphans);
            }
        }

        public sealed class AttachmentMapping : ClassMapping<Attachment>
        {
            public AttachmentMapping()
            {
                Table("attachments");
                Id<Guid>("_id");
                ManyToOne<Customer, Guid>("_customer");
            }
        }

        public sealed class OrderMapping : ClassMapping<Order>
        {
            public OrderMapping()
            {
                Table("orders");
                Id<Guid>("_id");
                Field<OrderNumber>("_number").ConvertedBy<OrderNumberConverter, string>();
                Field<OrderStatus>("_status").ConvertedBy<OrderStatusConverter, string>();
                Field<long>("_quantity");
                Field<decimal>("_weight");
                Field<int>("_priority");
                Field<string?>("_notes");

                Component<Money>("_total", total =>
                {
                    total.Property(money => money.Amount);
                    total.Property(money => money.Currency);
                });

                ManyToOne<Customer?, Guid>("_customer");
                OneToMany<OrderLine>("_lines").Inverse("_order").Cascade(Cascade.All | Cascade.DeleteOrphans);
                OneToMany<OrderEvent>("_events").Inverse("_order").Cascade(Cascade.All);
                OneToMany<OrderRemark>("_remarks").Key("order_id").Cascade(Cascade.All | Cascade.DeleteOrphans);
                OneToMany<Attachment>("_attachments").Key("order_id").Cascade(Cascade.All | Cascade.DeleteOrphans);
            }
        }

        public sealed class OrderRemarkMapping : ClassMapping<OrderRemark>
        {
            public OrderRemarkMapping()
            {
                Table("order_remarks");
                Id<Guid>("_id");
                Field<string>("_text");
            }
        }

        public sealed class OrderEventMapping : ClassMapping<OrderEvent>
        {
            public OrderEventMapping()
            {
                Table("order_events");
                Id<Guid>("_id");
                ManyToOne<Order, Guid>("_order");
            }
        }

        public sealed class OrderLineMapping : ClassMapping<OrderLine>
        {
            public OrderLineMapping()
            {
                Table("order_lines");
                Id<Guid>("_id");
                ManyToOne<Order, Guid>("_order");

                // Beside the key of the reference above, OrderId, this gives the columns a second
                // member that differs from it only by case: Orderid.
                Field<string>("_orderid").Column("order_code");
            }
        }
        """;

    public const string PersonMapping = """
        using System;
        using Shop;
        using Torpor.Mapping;

        namespace Shop.Persistence;

        public sealed class PersonMapping : ClassMapping<Person>
        {
            public PersonMapping()
            {
                Table("people");
                Id<Guid>("_id");
            }
        }
        """;

    /// <summary>A context of the <c>Shop.Persistence</c> namespace listing orders and customers.</summary>
    public const string TradingSession = """
        using Shop;
        using Torpor.Contexts;

        namespace Shop.Persistence;

        [Aggregate(typeof(Order))]
        [Aggregate(typeof(Customer))]
        public sealed partial class TradingSession;
        """;

    /// <summary>A file of the <c>Shop.Persistence</c> namespace with the context API in scope.</summary>
    public static string PersistenceFile(string declarations) => $$"""
        using System;
        using System.Collections.Generic;
        using System.Threading;
        using System.Threading.Tasks;
        using Shop;
        using Torpor.Contexts;
        using Torpor.Sessions;

        namespace Shop.Persistence;

        {{declarations}}
        """;

    /// <summary>A part of <c>TradingSession.CustomerRepository</c> with the given members, in a file of its own.</summary>
    public static string CustomerRepositoryPart(string members) =>
        PersistenceFile(
            $$"""
            public sealed partial class TradingSession
            {
                public sealed partial class CustomerRepository
                {
                    {{members}}
                }
            }
            """
        );

    /// <summary>A part of <c>TradingSession.OrderRepository</c> with the given members, in a file of its own.</summary>
    public static string OrderRepositoryPart(string members) =>
        PersistenceFile(
            $$"""
            public sealed partial class TradingSession
            {
                public sealed partial class OrderRepository
                {
                    {{members}}
                }
            }
            """
        );
}
