using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Npgsql;
using Ordering.Domain.Orders;
using Ordering.Persistence;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Npgsql.Scenarios.NativeSql.TypedArrays;
using Torpor.Npgsql.Scenarios.SqlQueries;
using Torpor.Sessions;

namespace Torpor.Npgsql.Scenarios.NativeSql;

/// <summary>
/// Arrays and lists of registered types bound as one native SQL parameter against PostgreSQL, under
/// JIT and Native AOT.
/// </summary>
public abstract class NativeSqlTypedArrayScenarios
{
    private readonly ScenarioDatabase _database;

    protected NativeSqlTypedArrayScenarios(ScenarioDatabase database) => _database = database;

    [Test]
    public async Task AnArrayOfTypedIdsMatchesAnyOfThem()
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var source = ArraySource();

        var factory = Factory(source, catalog =>
        {
            OrderingMappings.AddTo(catalog);
            catalog.Add<WorkItemPersistence, WorkItem, Guid, WorkItemSnapshot>();
        });

        await using var session = factory.OpenSession();
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();

        await scenario.Orders.InsertAsync(first, "placed", "first");
        await scenario.Orders.InsertAsync(second, "placed", "second");

        var ids = new OrderId[]
        {
            OrderId.From(first),
            OrderId.From(second),
            OrderId.From(Guid.NewGuid()),
        };

        var list = new List<OrderId> { OrderId.From(second) };

        var byArray = await session
            .CreateSQLQuery($"SELECT count(*) FROM orders WHERE id = ANY({ids})")
            .UniqueResultAsync<long>();

        var byList = await session
            .CreateSQLQuery($"SELECT count(*) FROM orders WHERE id = ANY({list})")
            .UniqueResultAsync<long>();

        var bySqlMethod = await new WorkQueue(session).WorkItems.CountOrdersAmong(ids);

        await Assert.That(byArray).IsEqualTo(2L);
        await Assert.That(byList).IsEqualTo(1L);
        await Assert.That(bySqlMethod).IsEqualTo(2L);
    }

    [Test]
    public async Task StructIdsOverIntAndLongAndClassValuesOverTextBindTheirElements()
    {
        await using var source = ArraySource();
        var factory = ShelfFactory(source);
        await using var session = factory.OpenSession();
        var seats = new SeatNumber[] { new(3), new(5) };
        var entries = new LedgerEntry?[] { new LedgerEntry(7), null };
        var skus = new Sku?[] { new Sku("A-1"), null };

        var seatText = await session
            .CreateSQLQuery($"SELECT array_to_string({seats}, ',')")
            .UniqueResultAsync<string>();

        var entryText = await session
            .CreateSQLQuery($"SELECT array_to_string({entries}, ',', 'null')")
            .UniqueResultAsync<string>();

        var skuText = await session
            .CreateSQLQuery($"SELECT array_to_string({skus}, ',', 'null')")
            .UniqueResultAsync<string>();

        await Assert.That(seatText).IsEqualTo("3,5");
        await Assert.That(entryText).IsEqualTo("7,null");
        await Assert.That(skuText).IsEqualTo("A-1,null");
    }

    [Test]
    public async Task EnumsStoredAsTextOrAsNumbersBindTheirStoredValues()
    {
        await using var source = ArraySource();

        var texts = Factory(source, catalog =>
            catalog.AddEnumConversion<Shade, string, ShadeAsText>("text")
        );

        var numbers = Factory(source, catalog =>
            catalog.AddEnumConversion<Shade, int, ShadeAsNumber>("integer")
        );

        await using var textSession = texts.OpenSession();
        await using var numberSession = numbers.OpenSession();
        var shades = new Shade[] { Shade.Dark, Shade.Light };
        var gaps = new Shade?[] { Shade.Dark, null };

        var labels = await textSession
            .CreateSQLQuery($"SELECT array_to_string({shades}, ',')")
            .UniqueResultAsync<string>();

        var values = await numberSession
            .CreateSQLQuery($"SELECT array_to_string({gaps}, ',', 'null')")
            .UniqueResultAsync<string>();

        await Assert.That(labels).IsEqualTo("dark,light");
        await Assert.That(values).IsEqualTo("1,null");
    }

    [Test]
    public async Task ANullArrayIsNullAndAnEmptyArrayHasNoElement()
    {
        await using var source = ArraySource();
        var factory = ShelfFactory(source);
        await using var session = factory.OpenSession();
        var missing = default(SeatNumber[]);
        var none = Array.Empty<SeatNumber>();

        var isNull = await session
            .CreateSQLQuery($"SELECT {missing} IS NULL")
            .UniqueResultAsync<bool>();

        var length = await session
            .CreateSQLQuery($"SELECT cardinality({none})")
            .UniqueResultAsync<int>();

        await Assert.That(isNull).IsTrue();
        await Assert.That(length).IsEqualTo(0);
    }

    [Test]
    public async Task AnArrayOfANativeEnumIsRefusedBeforeAnythingIsSent()
    {
        await using var source = ArraySource();

        var factory = Factory(source, catalog =>
            catalog.AddNativeEnumConversion<Shade, ShadeAsText>("native", "shade")
        );

        await using var session = factory.OpenSession();
        var shades = new Shade[] { Shade.Dark };

        await Assert
            .That(() => session.CreateSQLQuery($"SELECT {shades}"))
            .Throws<InvalidOperationException>()
            .WithMessageContaining(nameof(Shade))
            .And.WithMessageContaining("not supported yet");
    }

    private NpgsqlDataSource ArraySource() =>
        new NpgsqlSlimDataSourceBuilder(_database.ConnectionString).EnableArrays().Build();

    private static SessionFactory ShelfFactory(NpgsqlDataSource source) =>
        Factory(source, catalog =>
        {
            catalog.AddStructConversion<SeatNumber, int, SeatNumberConverter>();
            catalog.AddStructConversion<LedgerEntry, long, LedgerEntryConverter>();
            catalog.AddClassConversion<Sku, string, SkuConverter>();
        });

    private static SessionFactory Factory(
        NpgsqlDataSource source,
        Action<MappingCatalog> register
    ) => SessionFactory.Create(NpgsqlProvider.Create(source), register);
}
