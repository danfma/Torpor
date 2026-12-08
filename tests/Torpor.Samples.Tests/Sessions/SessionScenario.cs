using System;
using Ordering.Domain.Customers;
using Ordering.Domain.Orders;
using Ordering.Domain.Pricing;
using Ordering.Persistence.Customers;
using Ordering.Persistence.Orders;
using Torpor.Samples.Tests.Labels;
using Torpor.Samples.Tests.Sessions.Fakes;
using Torpor.Sessions;
using Torpor.Sql.Binding;
using Torpor.Sql.Dialects;
using Torpor.Sql.Failures;
using Torpor.Sql.Providers;
using Torpor.Sql.Syntax;

namespace Torpor.Samples.Tests.Sessions;

/// <summary>
/// A session factory over the PostgreSQL dialect and a fake database, with the real generated
/// persistences. By default the fake driver cannot batch, so a flush sends one command per write;
/// with <c>batching</c>, the driver can batch and the provider declares that value. A
/// <c>classifier</c> replaces the provider's default failure classification, a <c>dialect</c>
/// replaces PostgreSQL's, and a <c>binder</c> replaces the recording fake binder.
/// </summary>
internal sealed class SessionScenario
{
    public SessionScenario(
        Action<MappingCatalog>? register = null,
        WriteBatching? batching = null,
        IFailureClassifier? classifier = null,
        ISqlDialect? dialect = null,
        IParameterBinder? binder = null
    )
    {
        Database = new FakeDatabase(supportsBatches: batching is not null);

        var provider = new DatabaseProvider(
            dialect ?? PostgreSqlDialect.Instance,
            binder ?? new FakeBinder(),
            new FakeDataSource(Database)
        );

        Factory = SessionFactory.Create(
            provider with
            {
                WriteBatching = batching ?? provider.WriteBatching,
                FailureClassifier = classifier ?? provider.FailureClassifier,
            },
            register ?? RegisterOrdersAndLabels
        );
    }

    public FakeDatabase Database { get; }

    public SessionFactory Factory { get; }

    /// <summary>The select that loads the lines of an order, which deleting a loaded order runs.</summary>
    public const string SelectOrderLines =
        "SELECT \"id\", \"description\", \"quantity\", \"order_id\" FROM \"order_lines\" WHERE \"order_id\" = $1";

    /// <summary>The same select for several tracked orders at once (<c>BatchSize(25)</c> on the lines, ADR-0016).</summary>
    public const string SelectOrderLinesOfOrders =
        "SELECT \"id\", \"description\", \"quantity\", \"order_id\" FROM \"order_lines\" WHERE \"order_id\" = ANY($1)";

    public static Order NewOrder(Guid id) =>
        new(
            OrderId.From(id),
            OrderNumber.From("2026-0042"),
            Money.From(99.9m, CurrencyCode.From("BRL"))
        );

    /// <summary>
    /// Registers the mappings a hand-registered order needs: its customer, for the reference, and its
    /// lines, which its collection loads and cascades to.
    /// </summary>
    public static void RegisterCustomers(MappingCatalog catalog)
    {
        catalog.Add<CustomerPersistence, Customer, CustomerId, CustomerSnapshot>();
        catalog.Add<OrderLinePersistence, OrderLine, Guid, OrderLineSnapshot>();
    }

    /// <summary>
    /// The Ordering sample's registry plus the label mapping. The registry of this test assembly is
    /// not used because it also holds the deliberately mismatched mappings.
    /// </summary>
    public static void RegisterOrdersAndLabels(MappingCatalog catalog)
    {
        global::Ordering.Persistence.TorporMappings.AddTo(catalog);
        catalog.Add<LabelPersistence, Label, Guid, LabelSnapshot>();
    }
}
