using System;
using Ordering.Domain.Orders;
using Ordering.Domain.Pricing;
using Torpor.Samples.Tests.Labels;
using Torpor.Samples.Tests.Sessions.Fakes;
using Torpor.Sessions;
using Torpor.Sql.Dialects;
using Torpor.Sql.Providers;

namespace Torpor.Samples.Tests.Sessions;

/// <summary>A session factory over the PostgreSQL dialect and a fake database, with the real generated persistences.</summary>
internal sealed class SessionScenario
{
    public SessionScenario(Action<MappingCatalog>? register = null)
    {
        Factory = SessionFactory.Create(
            new DatabaseProvider(
                PostgreSqlDialect.Instance,
                new FakeBinder(),
                new FakeDataSource(Database)
            ),
            register ?? RegisterOrdersAndLabels
        );
    }

    public FakeDatabase Database { get; } = new();

    public SessionFactory Factory { get; }

    public static Order NewOrder(Guid id) =>
        new(
            OrderId.From(id),
            OrderNumber.From("2026-0042"),
            Money.From(99.9m, CurrencyCode.From("BRL"))
        );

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
