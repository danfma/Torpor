using System;
using System.Data.Common;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Threading;
using Torpor.Sessions;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Loading;
using Torpor.Sessions.Tracking;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Sql.Dialects;

namespace Torpor.Tests.Sessions.Fakes;

/// <summary>An entity of two text columns, keyed by a string.</summary>
internal sealed class Widget(string id, string name)
{
    public string Id { get; } = id;

    public string Name { get; set; } = name;
}

internal readonly record struct WidgetSnapshot(string Name);

/// <summary>
/// A hand-written persistence that reads every column through the map. A NULL key reads as null; a
/// NULL name makes <c>Hydrate</c> throw, as a NULL in a non-nullable member does, so a row with a
/// NULL name proves whether a call hydrated.
/// </summary>
internal class WidgetPersistence : IEntityPersistence<Widget, string, WidgetSnapshot>
{
    public static void FillTenant(Widget entity, Guid tenant) { }

    public static void EnsureTenant(
        Widget entity,
        Guid tenant,
        TenantAssignment assignment,
        string operation
    ) { }

    public static EntityShape Shape { get; } =
        EntityShape.Create(TableName.From("widgets"), ["id", "name"], ["id"]);

    public static string ReadId<TColumns>(DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap =>
        reader.IsDBNull(columns[0]) ? null! : reader.GetString(columns[0]);

    public static Widget Hydrate<TColumns>(DbDataReader reader, TColumns columns, string id)
        where TColumns : struct, IColumnMap => new(id, reader.GetString(columns[1]));

    public static WidgetSnapshot Capture(Widget entity) => new(entity.Name);

    public static string IdOf(Widget entity) => entity.Id;

    public static ColumnSet Changes(Widget entity, in WidgetSnapshot snapshot) =>
        entity.Name == snapshot.Name ? default : default(ColumnSet).With(1);

    public static void BindId(string id, ParameterSink sink) { }

    public static void BindInsert(Widget entity, ParameterSink sink) { }

    public static void BindUpdate(
        Widget entity,
        ColumnSet changes,
        VersionWrite version,
        ParameterSink sink
    ) { }

    public static void BindVersion(Widget entity, ParameterSink sink) { }

    public static void Refresh<TColumns>(Widget entity, DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap { }

    public static void RefreshVersion<TColumns>(
        Widget entity,
        DbDataReader reader,
        TColumns columns
    )
        where TColumns : struct, IColumnMap { }

    public static bool MatchesRowVersion<TColumns>(
        Widget entity,
        DbDataReader reader,
        TColumns columns
    )
        where TColumns : struct, IColumnMap => true;

    public static void AdvanceVersion(Widget entity) { }

    public static void AcceptGeneratedVersion(Widget entity, uint version) { }

    public static void AcceptInsertedVersion(Widget entity) { }

    public static void VerifyGeneratedVersion(uint version) { }

    public static EntityAssociations Associations => EntityAssociations.None;

    public static void AttachLoaders(
        Widget entity,
        AssociationLoaders loaders,
        EntityOrigin origin
    ) { }

    public static void CascadeCollections(Widget entity, CollectionCascade cascade) { }

    public static void Verify() { }
}

/// <summary>
/// <see cref="WidgetPersistence"/> with a hook that runs inside <c>Hydrate</c>, after the probes
/// missed, as a converter that calls back into the session would (ADR-0006, Decision 9, the
/// re-entrancy window). The hook flows with the test's execution context, so parallel tests do not
/// see each other's hooks.
/// </summary>
internal sealed class HookedWidgetPersistence : IEntityPersistence<Widget, string, WidgetSnapshot>
{
    public static void FillTenant(Widget entity, Guid tenant) { }

    public static void EnsureTenant(
        Widget entity,
        Guid tenant,
        TenantAssignment assignment,
        string operation
    ) { }

    private static readonly AsyncLocal<Action<string>?> Hook = new();

    public static EntityShape Shape => WidgetPersistence.Shape;

    /// <summary>Sets the action <c>Hydrate</c> runs with the row's key, or clears it.</summary>
    public static Action<string>? DuringHydrate
    {
        get => Hook.Value;
        set => Hook.Value = value;
    }

    public static string ReadId<TColumns>(DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap => WidgetPersistence.ReadId(reader, columns);

    public static Widget Hydrate<TColumns>(DbDataReader reader, TColumns columns, string id)
        where TColumns : struct, IColumnMap
    {
        DuringHydrate?.Invoke(id);

        return WidgetPersistence.Hydrate(reader, columns, id);
    }

    public static WidgetSnapshot Capture(Widget entity) => WidgetPersistence.Capture(entity);

    public static string IdOf(Widget entity) => entity.Id;

    public static ColumnSet Changes(Widget entity, in WidgetSnapshot snapshot) =>
        WidgetPersistence.Changes(entity, snapshot);

    public static void BindId(string id, ParameterSink sink) { }

    public static void BindInsert(Widget entity, ParameterSink sink) { }

    public static void BindUpdate(
        Widget entity,
        ColumnSet changes,
        VersionWrite version,
        ParameterSink sink
    ) { }

    public static void BindVersion(Widget entity, ParameterSink sink) { }

    public static void Refresh<TColumns>(Widget entity, DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap { }

    public static void RefreshVersion<TColumns>(
        Widget entity,
        DbDataReader reader,
        TColumns columns
    )
        where TColumns : struct, IColumnMap { }

    public static bool MatchesRowVersion<TColumns>(
        Widget entity,
        DbDataReader reader,
        TColumns columns
    )
        where TColumns : struct, IColumnMap => true;

    public static void AdvanceVersion(Widget entity) { }

    public static void AcceptGeneratedVersion(Widget entity, uint version) { }

    public static void AcceptInsertedVersion(Widget entity) { }

    public static void VerifyGeneratedVersion(uint version) { }

    public static EntityAssociations Associations => EntityAssociations.None;

    public static void AttachLoaders(
        Widget entity,
        AssociationLoaders loaders,
        EntityOrigin origin
    ) { }

    public static void CascadeCollections(Widget entity, CollectionCascade cascade) { }

    public static void Verify() { }
}

/// <summary>An entity keyed by a value type.</summary>
internal sealed class Gadget(int id, string name)
{
    public int Id { get; } = id;

    public string Name { get; set; } = name;
}

/// <summary>The persistence of <see cref="Gadget"/>: the key column holds the number as text.</summary>
internal sealed class GadgetPersistence : IEntityPersistence<Gadget, int, WidgetSnapshot>
{
    public static void FillTenant(Gadget entity, Guid tenant) { }

    public static void EnsureTenant(
        Gadget entity,
        Guid tenant,
        TenantAssignment assignment,
        string operation
    ) { }

    public static EntityShape Shape { get; } =
        EntityShape.Create(TableName.From("gadgets"), ["id", "name"], ["id"]);

    public static int ReadId<TColumns>(DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap =>
        int.Parse(reader.GetString(columns[0]), CultureInfo.InvariantCulture);

    public static Gadget Hydrate<TColumns>(DbDataReader reader, TColumns columns, int id)
        where TColumns : struct, IColumnMap => new(id, reader.GetString(columns[1]));

    public static WidgetSnapshot Capture(Gadget entity) => new(entity.Name);

    public static int IdOf(Gadget entity) => entity.Id;

    public static ColumnSet Changes(Gadget entity, in WidgetSnapshot snapshot) =>
        entity.Name == snapshot.Name ? default : default(ColumnSet).With(1);

    public static void BindId(int id, ParameterSink sink) { }

    public static void BindInsert(Gadget entity, ParameterSink sink) { }

    public static void BindUpdate(
        Gadget entity,
        ColumnSet changes,
        VersionWrite version,
        ParameterSink sink
    ) { }

    public static void BindVersion(Gadget entity, ParameterSink sink) { }

    public static void Refresh<TColumns>(Gadget entity, DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap { }

    public static void RefreshVersion<TColumns>(
        Gadget entity,
        DbDataReader reader,
        TColumns columns
    )
        where TColumns : struct, IColumnMap { }

    public static bool MatchesRowVersion<TColumns>(
        Gadget entity,
        DbDataReader reader,
        TColumns columns
    )
        where TColumns : struct, IColumnMap => true;

    public static void AdvanceVersion(Gadget entity) { }

    public static void AcceptGeneratedVersion(Gadget entity, uint version) { }

    public static void AcceptInsertedVersion(Gadget entity) { }

    public static void VerifyGeneratedVersion(uint version) { }

    public static EntityAssociations Associations => EntityAssociations.None;

    public static void AttachLoaders(
        Gadget entity,
        AssociationLoaders loaders,
        EntityOrigin origin
    ) { }

    public static void CascadeCollections(Gadget entity, CollectionCascade cascade) { }

    public static void Verify() { }
}

/// <summary>Builds trackers and column maps over the fake persistences.</summary>
internal static class Widgets
{
    public static EntityTracker<Widget, string> NewTracker() =>
        new EntityTracker<Widget, string, WidgetSnapshot, WidgetPersistence, NoOwnership<Widget>>(
            Statements(WidgetPersistence.Shape),
            flushRank: 0,
            AssociationLoaders.None,
            default
        );

    public static EntityTracker<Widget, string> NewHookedTracker() =>
        new EntityTracker<
            Widget,
            string,
            WidgetSnapshot,
            HookedWidgetPersistence,
            NoOwnership<Widget>
        >(
            Statements(HookedWidgetPersistence.Shape),
            flushRank: 0,
            AssociationLoaders.None,
            default
        );

    /// <summary>A tracker of widgets whose name stands in for a version (<see cref="RevisedWidgetPersistence"/>).</summary>
    public static EntityTracker<Widget, string> NewRevisedTracker() =>
        new EntityTracker<
            Widget,
            string,
            WidgetSnapshot,
            RevisedWidgetPersistence,
            NoOwnership<Widget>
        >(
            Statements(RevisedWidgetPersistence.Shape),
            flushRank: 0,
            AssociationLoaders.None,
            default
        );

    public static EntityTracker<Gadget, int> NewGadgetTracker() =>
        new EntityTracker<Gadget, int, WidgetSnapshot, GadgetPersistence, NoOwnership<Gadget>>(
            Statements(GadgetPersistence.Shape),
            flushRank: 0,
            AssociationLoaders.None,
            default
        );

    /// <summary>A row whose columns arrive reversed (<c>name</c>, then <c>id</c>), read through a map.</summary>
    public static TEntity Row<TEntity>(EntityTracker<TEntity> tracker, string? id, string? name)
        where TEntity : class =>
        tracker.Materialize(
            new OneRowReader(["name", "id"], [name, id]),
            Map(1, 0),
            EntityRefresh.None,
            default,
            out _
        );

    /// <summary><see cref="Row"/> read by the call that owns the tracker's open staging set.</summary>
    public static TEntity StagedRow<TEntity>(
        EntityTracker<TEntity> tracker,
        string? id,
        string? name
    )
        where TEntity : class =>
        tracker.MaterializeStaged(
            new OneRowReader(["name", "id"], [name, id]),
            Map(1, 0),
            EntityRefresh.None,
            default,
            out _
        );

    public static ColumnMap Map(params int[] readerOrdinals) => NewColumnMap(readerOrdinals);

    internal static EntityStatements Statements(EntityShape shape) =>
        new(shape, PostgreSqlDialect.Instance, PlaceholderStyle.Positional);

    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern ColumnMap NewColumnMap(int[] readerOrdinals);
}
