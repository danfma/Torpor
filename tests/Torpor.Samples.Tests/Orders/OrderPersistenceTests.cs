using System;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Ordering.Domain.Orders;
using Ordering.Domain.Pricing;
using Ordering.Domain.Versioning;
using Ordering.Persistence.Orders;
using Torpor.Samples.Tests.Contract;
using Torpor.Samples.Tests.Sessions;
using Torpor.Sessions;
using Torpor.Sql;
using OrderContract = Torpor.Samples.Tests.Contract.PersistenceContract<
    Ordering.Persistence.Orders.OrderPersistence,
    Ordering.Domain.Orders.Order,
    Ordering.Domain.Orders.OrderId,
    Ordering.Persistence.Orders.OrderSnapshot
>;

namespace Torpor.Samples.Tests.Orders;

public sealed class OrderPersistenceTests
{
    private static readonly Guid Id = Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964ff");

    private static readonly DateTimeOffset PlacedAt = new(2026, 12, 3, 10, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task ShapeListsColumnsInMappingOrderWithTheIdentifierAsKey()
    {
        var shape = OrderContract.Shape;

        // String comparison instead of IsEquivalentTo, which is not AOT-compatible.
        await Assert.That(shape.Table == TableName.From("orders")).IsTrue();

        await Assert
            .That(string.Join(",", shape.Columns.ToArray()))
            .IsEqualTo(
                "id,number,status,notes,placed_at,version,total_amount,total_currency,customer_id"
            );

        await Assert.That(string.Join(",", shape.KeyOrdinals.ToArray())).IsEqualTo("0");
    }

    [Test]
    public async Task ShapeIsCached()
    {
        await Assert.That(ReferenceEquals(OrderContract.Shape, OrderContract.Shape)).IsTrue();
    }

    [Test]
    public async Task HydratesEveryMappedField()
    {
        using var reader = OrderRows.Single(Id, "placed", "fragile", PlacedAt);

        var order = OrderContract.Load(reader);

        await Assert.That(order.Id).IsEqualTo(OrderId.From(Id));
        await Assert.That(order.Number).IsEqualTo(OrderNumber.From("2026-0001"));
        await Assert.That(order.Status).IsEqualTo(OrderStatus.Placed);
        await Assert.That(order.Notes).IsEqualTo("fragile");
        await Assert.That(order.PlacedAt).IsEqualTo(PlacedAt);
        await Assert.That(order.Version).IsEqualTo(3);
        await Assert.That(order.Total.Amount).IsEqualTo(10.5m);

        // Read through CurrencyCodeConverter, which normalizes "brl" with CurrencyCode.From.
        await Assert.That(order.Total.Currency).IsEqualTo(CurrencyCode.From("BRL"));
    }

    [Test]
    public async Task ReadIdReadsOnlyTheKeyColumn()
    {
        using var reader = OrderRows.Single(Id, "placed", "fragile", PlacedAt);

        var id = OrderContract.ReadId(reader, default(OrderedColumns));

        await Assert.That(id).IsEqualTo(OrderId.From(Id));
        await Assert.That(reader.TypedReads).IsEqualTo("GetGuid(0)");
        await Assert.That(reader.FieldValueReads).IsEqualTo("");
    }

    [Test]
    public async Task HydrateTakesTheIdentifierAndNeverReadsTheKeyColumn()
    {
        var given = OrderId.From(Guid.Parse("0a3f1c2e-0000-4000-8000-000000000001"));

        using var reader = OrderRows.Single(Id, "placed", "fragile", PlacedAt);

        var order = OrderContract.Hydrate(reader, default(OrderedColumns), given);

        await Assert.That(order.Id).IsEqualTo(given);

        await Assert
            .That(reader.TypedReads)
            .IsEqualTo(
                "GetString(1),GetString(2),GetString(3),GetInt32(5),GetDecimal(6),GetString(7)"
            );
    }

    [Test]
    public async Task ReadsEveryColumnThroughTheColumnMap()
    {
        var columns = OrderRows.Columns(Id, "placed", "fragile", PlacedAt);
        var map = new ReversedColumns(columns.Length);

        Array.Reverse(columns);

        using var reader = new RowReader(columns);

        reader.Read();

        var order = OrderContract.Hydrate(reader, map, OrderContract.ReadId(reader, map));

        await Assert.That(order.Id).IsEqualTo(OrderId.From(Id));
        await Assert.That(order.Number).IsEqualTo(OrderNumber.From("2026-0001"));
        await Assert.That(order.Status).IsEqualTo(OrderStatus.Placed);
        await Assert.That(order.Notes).IsEqualTo("fragile");
        await Assert.That(order.PlacedAt).IsEqualTo(PlacedAt);
        await Assert.That(order.Version).IsEqualTo(3);
        await Assert.That(order.Total).IsEqualTo(Money.From(10.5m, CurrencyCode.From("BRL")));
    }

    [Test]
    public async Task HydratesNullColumnsAsNull()
    {
        using var reader = OrderRows.Single(Guid.NewGuid(), "draft", notes: null, placedAt: null);

        var order = OrderContract.Load(reader);

        await Assert.That(order.Notes).IsNull();
        await Assert.That(order.PlacedAt).IsNull();
    }

    [Test]
    public async Task HydratesTheTypedSetWithTypedGettersAndNeverWithGetValue()
    {
        using var reader = OrderRows.Single(Id, "placed", "fragile", PlacedAt);

        _ = OrderContract.Load(reader);

        await Assert.That(reader.ValueReads).IsEqualTo(0);

        await Assert
            .That(reader.TypedReads)
            .IsEqualTo(
                "GetGuid(0),GetString(1),GetString(2),GetString(3),GetInt32(5),GetDecimal(6),GetString(7)"
            );

        // DateTimeOffset has no typed getter on DbDataReader.
        await Assert.That(reader.FieldValueReads).IsEqualTo("4");
    }

    [Test]
    public async Task SkipsEveryGetterForNullColumns()
    {
        using var reader = OrderRows.Single(Id, "draft", notes: null, placedAt: null);

        _ = OrderContract.Load(reader);

        await Assert.That(reader.ValueReads).IsEqualTo(0);

        await Assert
            .That(reader.TypedReads)
            .IsEqualTo(
                "GetGuid(0),GetString(1),GetString(2),GetInt32(5),GetDecimal(6),GetString(7)"
            );

        await Assert.That(reader.FieldValueReads).IsEqualTo("");
    }

    [Test]
    public async Task CapturesEveryMappedMember()
    {
        using var reader = OrderRows.Single(Id, "placed", "fragile", PlacedAt);
        var order = OrderContract.Load(reader);

        var snapshot = OrderContract.Capture(order);

        await Assert.That(snapshot.Id).IsEqualTo(OrderId.From(Id));
        await Assert.That(snapshot.Number).IsEqualTo(OrderNumber.From("2026-0001"));
        await Assert.That(snapshot.Status).IsEqualTo(OrderStatus.Placed);
        await Assert.That(snapshot.Notes).IsEqualTo("fragile");
        await Assert.That(snapshot.PlacedAt).IsEqualTo(PlacedAt);
        await Assert.That(snapshot.Version).IsEqualTo(3);
        await Assert.That(snapshot.Total).IsEqualTo(Money.From(10.5m, CurrencyCode.From("BRL")));
    }

    [Test]
    public async Task ReadsTheIdentifier()
    {
        var order = NewOrder();

        await Assert.That(OrderContract.IdOf(order)).IsEqualTo(OrderId.From(Id));
    }

    [Test]
    public async Task HasNoChangesRightAfterCapture()
    {
        var order = Loaded();
        var snapshot = OrderContract.Capture(order);

        await Assert.That(OrderContract.Changes(order, snapshot).IsEmpty).IsTrue();
    }

    [Test]
    public async Task ChangesListExactlyTheColumnsOfChangedMembers()
    {
        var order = Loaded();
        var snapshot = OrderContract.Capture(order);

        order.Place(PlacedAt);

        // Status (2) and placed_at (4), nothing else.
        await Assert.That(OrderContract.ChangedOrdinals(order, snapshot)).IsEqualTo("2,4");
    }

    [Test]
    public async Task ChangedComponentSetsAllItsColumns()
    {
        var order = Loaded();
        var snapshot = OrderContract.Capture(order);

        // Only the amount differs, yet total_amount (6) and total_currency (7) are both set.
        order.Reprice(Money.From(11m, CurrencyCode.From("BRL")));

        await Assert.That(OrderContract.ChangedOrdinals(order, snapshot)).IsEqualTo("6,7");
    }

    [Test]
    public async Task ChangesIncludeNotes()
    {
        var order = Loaded();
        var snapshot = OrderContract.Capture(order);

        order.Annotate("fragile");

        await Assert.That(OrderContract.ChangedOrdinals(order, snapshot)).IsEqualTo("3");
    }

    [Test]
    public async Task ChangesIncludeInitOnlyNumber()
    {
        var order = Loaded();
        var snapshot = OrderContract.Capture(order);

        // Number is init-only: the domain cannot change it after creation, only a field write can.
        NumberField(order) = OrderNumber.From("2026-0002");

        await Assert.That(OrderContract.ChangedOrdinals(order, snapshot)).IsEqualTo("1");
    }

    [Test]
    public async Task ChangesNeverIncludeTheInheritedVersion()
    {
        var order = Loaded();
        var snapshot = OrderContract.Capture(order);

        // The persistence layer maintains the version (ADR-0010): it is not dirty-checked.
        VersionField(order)++;

        await Assert.That(OrderContract.ChangedOrdinals(order, snapshot)).IsEqualTo("");
    }

    [Test]
    public async Task BindsTheIdentifierThroughItsConverter()
    {
        var binder = new RecordingBinder();

        OrderContract.BindId(OrderId.From(Id), binder.Sink());

        await Assert.That(binder.ToString()).IsEqualTo($"Guid:{Id}");
    }

    [Test]
    public async Task BindsEveryColumnForInsertInOrdinalOrder()
    {
        var binder = new RecordingBinder();

        OrderContract.BindInsert(NewOrder(), binder.Sink());

        // Converted columns bind their provider type; NULLs are typed with it, through AddNull.
        await Assert
            .That(binder.ToString())
            .IsEqualTo(
                $"Guid:{Id} | String:2026-0001 | String:draft | String:NULL | DateTimeOffset:NULL"
                    + " | Int32:0 | Decimal:10.5 | String:BRL | Guid:NULL"
            );
    }

    [Test]
    public async Task SendsChangedColumnsAscendingThenTheKeyAsTheUpdateNumbersThem()
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", notes: null, placedAt: null));

        await using var session = scenario.Factory.OpenSession();

        var order = await session.GetAsync<Order, OrderId>(OrderId.From(Id));

        order!.Annotate("fragile");
        order.Place(PlacedAt);
        await session.FlushAsync();

        var update = scenario.Database.Commands[^1];

        await Assert
            .That(update.Sql)
            .IsEqualTo(
                "UPDATE \"orders\" SET \"status\" = $1, \"notes\" = $2, \"placed_at\" = $3, \"version\" = $4 WHERE \"id\" = $5 AND \"version\" = $6"
            );

        await Assert
            .That(update.ParameterText)
            .IsEqualTo(
                "String:placed | String:fragile | DateTimeOffset:12/03/2026 10:00:00 +00:00"
                    + $" | Int32:4 | Guid:{Id} | Int32:3"
            );
    }

    [Test]
    public async Task BindsAComponentWithAllItsColumns()
    {
        var order = Loaded();
        var binder = new RecordingBinder();

        OrderContract.BindUpdate(
            order,
            default(ColumnSet).With(7).With(6),
            VersionWrite.Checked,
            binder.Sink()
        );

        await Assert
            .That(binder.ToString())
            .IsEqualTo($"Decimal:10.5 | String:BRL | Int32:4 | Guid:{Id} | Int32:3");
    }

    [Test]
    public async Task RejectsTheKeyAsAnUpdatedColumn()
    {
        var binder = new RecordingBinder();

        await Assert
            .That(() =>
                OrderContract.BindUpdate(
                    Loaded(),
                    default(ColumnSet).With(0),
                    VersionWrite.Checked,
                    binder.Sink()
                )
            )
            .Throws<ArgumentOutOfRangeException>();
    }

    [Test]
    public async Task RejectsTheVersionAsAnUpdatedColumn()
    {
        var binder = new RecordingBinder();

        await Assert
            .That(() =>
                OrderContract.BindUpdate(
                    Loaded(),
                    default(ColumnSet).With(5),
                    VersionWrite.Checked,
                    binder.Sink()
                )
            )
            .Throws<ArgumentOutOfRangeException>();
    }

    [Test]
    public async Task BindsTheVersionForADeleteAndAdvancesItWhenTheWriteIsAccepted()
    {
        var order = Loaded();
        var binder = new RecordingBinder();

        OrderContract.BindVersion(order, binder.Sink());
        OrderContract.AdvanceVersion(order);

        await Assert.That(binder.ToString()).IsEqualTo("Int32:3");
        await Assert.That(order.Version).IsEqualTo(4);
    }

    /// <summary>A locked read compares the row of a tracked entity with it instead of hydrating it again (ADR-0020).</summary>
    [Test]
    public async Task ComparesTheVersionColumnOfARowWithTheEntitysVersionAndReadsNothingElse()
    {
        var order = Loaded();

        using var same = OrderRows.Single(Id, "placed", "changed elsewhere", PlacedAt);

        await Assert
            .That(OrderContract.MatchesRowVersion(order, same, default(OrderedColumns)))
            .IsTrue();

        await Assert.That(same.TypedReads).IsEqualTo("GetInt32(5)");
        await Assert.That(same.FieldValueReads).IsEqualTo("");

        OrderContract.AdvanceVersion(order);

        using var behind = OrderRows.Single(Id, "draft", notes: null, placedAt: null);

        await Assert
            .That(OrderContract.MatchesRowVersion(order, behind, default(OrderedColumns)))
            .IsFalse();
    }

    [Test]
    public async Task ComparesTheVersionColumnWhereTheColumnMapPutsIt()
    {
        var order = Loaded();

        using var reader = new RowReader([("version", 3), ("id", Id)]);

        reader.Read();

        var columns = new ReversedColumns(count: 6);

        await Assert.That(OrderContract.MatchesRowVersion(order, reader, columns)).IsTrue();
        await Assert.That(reader.TypedReads).IsEqualTo("GetInt32(0)");
    }

    [Test]
    public async Task VerifiesMatchingMapping()
    {
        await Assert.That(OrderContract.Verify).ThrowsNothing();
    }

    [Test]
    public async Task VerifiesEveryMappingOfTheAssembly()
    {
        await Assert.That(global::Ordering.Persistence.TorporMappings.VerifyAll).ThrowsNothing();
    }

    [Test]
    public async Task RegistersEveryMappingOfTheAssembly()
    {
        var catalog = new MappingCatalog();

        global::Ordering.Persistence.TorporMappings.AddTo(catalog);

        // MappingCatalog.Add rejects an entity already registered, so this proves AddTo added it.
        await Assert
            .That(() => catalog.Add<OrderPersistence, Order, OrderId, OrderSnapshot>())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("already registered");
    }

    private static Order NewOrder() =>
        new(
            OrderId.From(Id),
            OrderNumber.From("2026-0001"),
            Money.From(10.5m, CurrencyCode.From("BRL"))
        );

    /// <summary>A draft order as loaded from a row, with no notes and not placed.</summary>
    private static Order Loaded()
    {
        using var reader = OrderRows.Single(Id, "draft", notes: null, placedAt: null);

        return OrderContract.Load(reader);
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "<Number>k__BackingField")]
    private static extern ref OrderNumber NumberField(Order order);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_version")]
    private static extern ref int VersionField(VersionedEntity entity);
}
