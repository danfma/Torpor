using System;
using System.Data.Common;
using Torpor.Sessions;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Loading;
using Torpor.Sql;
using Torpor.Sql.Binding;

namespace Torpor.Tests.Sessions.Fakes;

/// <summary>
/// <see cref="WidgetPersistence"/> whose name stands in for a version: a row agrees with a tracked
/// widget only while it holds the widget's name, so a locked read of a row with another name finds
/// the widget stale (ADR-0020).
/// </summary>
internal sealed class RevisedWidgetPersistence : IEntityPersistence<Widget, string, WidgetSnapshot>
{
    public static EntityShape Shape => WidgetPersistence.Shape;

    public static EntityAssociations Associations => EntityAssociations.None;

    public static void FillTenant(Widget entity, Guid tenant) { }

    public static void EnsureTenant(
        Widget entity,
        Guid tenant,
        TenantAssignment assignment,
        string operation
    ) { }

    public static string ReadId<TColumns>(DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap => WidgetPersistence.ReadId(reader, columns);

    public static Widget Hydrate<TColumns>(DbDataReader reader, TColumns columns, string id)
        where TColumns : struct, IColumnMap => WidgetPersistence.Hydrate(reader, columns, id);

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
        where TColumns : struct, IColumnMap => reader.GetString(columns[1]) == entity.Name;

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

    public static void AdvanceVersion(Widget entity) { }

    public static void AcceptGeneratedVersion(Widget entity, uint version) { }

    public static void AcceptInsertedVersion(Widget entity) { }

    public static void VerifyGeneratedVersion(uint version) { }

    public static void AttachLoaders(
        Widget entity,
        AssociationLoaders loaders,
        EntityOrigin origin
    ) { }

    public static void CascadeCollections(Widget entity, CollectionCascade cascade) { }

    public static void Verify() { }
}
