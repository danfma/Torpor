using System;
using System.Data.Common;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sql;
using Torpor.Sql.Binding;

namespace Torpor.Tests.Sessions;

public sealed class MappingCatalogTests
{
    [Test]
    public async Task RegistersAndFindsAnEntity()
    {
        var catalog = new MappingCatalog();

        catalog.Add<WidgetPersistence, Widget, int, WidgetSnapshot>();

        var found = catalog.TryGet<Widget, int>(out var model);

        await Assert.That(found).IsTrue();
        await Assert.That(model!.Shape.Table).IsEqualTo("widgets");
        await Assert.That(model.EntityName).Contains(nameof(Widget));
    }

    [Test]
    public async Task ReportsAnUnregisteredEntityAsMissing()
    {
        var catalog = new MappingCatalog();

        await Assert.That(catalog.TryGet<Gadget, int>(out var model)).IsFalse();
        await Assert.That(model).IsNull();
    }

    [Test]
    public async Task CatalogsDoNotShareRegistrations()
    {
        new MappingCatalog().Add<WidgetPersistence, Widget, int, WidgetSnapshot>();

        await Assert.That(new MappingCatalog().TryGet<Widget, int>(out _)).IsFalse();
    }

    [Test]
    public async Task RejectsDuplicateRegistrationNamingTheEntity()
    {
        var catalog = new MappingCatalog();

        catalog.Add<WidgetPersistence, Widget, int, WidgetSnapshot>();

        await Assert
            .That(() => catalog.Add<WidgetPersistence, Widget, int, WidgetSnapshot>())
            .Throws<InvalidOperationException>()
            .WithMessageContaining(typeof(Widget).FullName!)
            .And.WithMessageContaining(typeof(WidgetPersistence).FullName!)
            .And.WithMessageContaining("already registered");
    }

    [Test]
    public async Task ChecksForADuplicateBeforeBuildingTheModel()
    {
        var catalog = new MappingCatalog();

        catalog.Add<WidgetPersistence, Widget, int, WidgetSnapshot>();

        // The shape of this persistence throws, so reaching it would hide the duplicate error.
        await Assert
            .That(() => catalog.Add<UnreachableShapePersistence, Widget, int, WidgetSnapshot>())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("already registered");
    }

    [Test]
    public async Task RejectsANullShape()
    {
        var catalog = new MappingCatalog();

        await Assert
            .That(() => catalog.Add<NullShapePersistence, Gadget, int, WidgetSnapshot>())
            .Throws<ArgumentNullException>();
    }

    [Test]
    public async Task NamesBothIdentifierTypesWithTheirNamespaces()
    {
        var catalog = new MappingCatalog();

        catalog.Add<WidgetPersistence, Widget, int, WidgetSnapshot>();

        await Assert
            .That(() => catalog.TryGet<Widget, Guid>(out _))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("'System.Int32'")
            .And.WithMessageContaining("'System.Guid'");
    }

    [Test]
    public async Task RegistersManyEntitiesWhoseSlotsGrowTheTable()
    {
        var catalog = new MappingCatalog();

        catalog.Add<WidgetPersistence, Widget, int, WidgetSnapshot>();
        catalog.Add<GadgetPersistence, Gadget, int, WidgetSnapshot>();
        catalog.Add<SprocketPersistence, Sprocket, int, WidgetSnapshot>();

        await Assert.That(catalog.TryGet<Widget, int>(out _)).IsTrue();
        await Assert.That(catalog.TryGet<Gadget, int>(out _)).IsTrue();
        await Assert.That(catalog.TryGet<Sprocket, int>(out _)).IsTrue();
    }

    [Test]
    public async Task RejectsAWrongIdentifierTypeNamingTheExpectedOne()
    {
        var catalog = new MappingCatalog();

        catalog.Add<WidgetPersistence, Widget, int, WidgetSnapshot>();

        await Assert
            .That(() => catalog.TryGet<Widget, Guid>(out _))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Int32");
    }

    [Test]
    public async Task VerifiesThroughTheClosedPersistence()
    {
        var catalog = new MappingCatalog();

        catalog.Add<WidgetPersistence, Widget, int, WidgetSnapshot>();
        catalog.TryGet<Widget, int>(out var model);

        model!.Verify();

        await Assert.That(WidgetPersistence.VerifyCalls).IsGreaterThan(0);
    }

    private sealed class Widget;

    private sealed class Gadget;

    private sealed class Sprocket;

    private readonly struct WidgetSnapshot;

    private sealed class UnreachableShapePersistence
        : IEntityPersistence<Widget, int, WidgetSnapshot>
    {
        public static EntityShape Shape => throw new InvalidOperationException("shape built");

        public static Widget Hydrate(DbDataReader reader) => new();

        public static WidgetSnapshot Capture(Widget entity) => default;

        public static int IdOf(Widget entity) => 0;

        public static ColumnSet Changes(Widget entity, in WidgetSnapshot snapshot) => default;

        public static void BindId(int id, ParameterSink sink) { }

        public static void BindInsert(Widget entity, ParameterSink sink) { }

        public static void BindUpdate(Widget entity, ColumnSet changes, ParameterSink sink) { }

        public static void Verify() { }
    }

    private sealed class NullShapePersistence : IEntityPersistence<Gadget, int, WidgetSnapshot>
    {
        public static EntityShape Shape => null!;

        public static Gadget Hydrate(DbDataReader reader) => new();

        public static WidgetSnapshot Capture(Gadget entity) => default;

        public static int IdOf(Gadget entity) => 0;

        public static ColumnSet Changes(Gadget entity, in WidgetSnapshot snapshot) => default;

        public static void BindId(int id, ParameterSink sink) { }

        public static void BindInsert(Gadget entity, ParameterSink sink) { }

        public static void BindUpdate(Gadget entity, ColumnSet changes, ParameterSink sink) { }

        public static void Verify() { }
    }

    private sealed class GadgetPersistence : IEntityPersistence<Gadget, int, WidgetSnapshot>
    {
        public static EntityShape Shape { get; } = EntityShape.Create("gadgets", ["id"], ["id"]);

        public static Gadget Hydrate(DbDataReader reader) => new();

        public static WidgetSnapshot Capture(Gadget entity) => default;

        public static int IdOf(Gadget entity) => 0;

        public static ColumnSet Changes(Gadget entity, in WidgetSnapshot snapshot) => default;

        public static void BindId(int id, ParameterSink sink) { }

        public static void BindInsert(Gadget entity, ParameterSink sink) { }

        public static void BindUpdate(Gadget entity, ColumnSet changes, ParameterSink sink) { }

        public static void Verify() { }
    }

    private sealed class SprocketPersistence : IEntityPersistence<Sprocket, int, WidgetSnapshot>
    {
        public static EntityShape Shape { get; } = EntityShape.Create("sprockets", ["id"], ["id"]);

        public static Sprocket Hydrate(DbDataReader reader) => new();

        public static WidgetSnapshot Capture(Sprocket entity) => default;

        public static int IdOf(Sprocket entity) => 0;

        public static ColumnSet Changes(Sprocket entity, in WidgetSnapshot snapshot) => default;

        public static void BindId(int id, ParameterSink sink) { }

        public static void BindInsert(Sprocket entity, ParameterSink sink) { }

        public static void BindUpdate(Sprocket entity, ColumnSet changes, ParameterSink sink) { }

        public static void Verify() { }
    }

    private sealed class WidgetPersistence : IEntityPersistence<Widget, int, WidgetSnapshot>
    {
        public static int VerifyCalls;

        public static EntityShape Shape { get; } = EntityShape.Create("widgets", ["id"], ["id"]);

        public static Widget Hydrate(DbDataReader reader) => new();

        public static WidgetSnapshot Capture(Widget entity) => default;

        public static int IdOf(Widget entity) => 0;

        public static ColumnSet Changes(Widget entity, in WidgetSnapshot snapshot) => default;

        public static void BindId(int id, ParameterSink sink) { }

        public static void BindInsert(Widget entity, ParameterSink sink) { }

        public static void BindUpdate(Widget entity, ColumnSet changes, ParameterSink sink) { }

        public static void Verify() => VerifyCalls++;
    }
}
