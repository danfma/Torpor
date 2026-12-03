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
            .WithMessageContaining(nameof(Widget))
            .And.WithMessageContaining("already registered");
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

    private readonly struct WidgetSnapshot;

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
