using System;
using System.Collections.Generic;
using System.Data.Common;
using Torpor.Sessions;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Loading;
using Torpor.Sql;
using Torpor.Sql.Binding;

namespace Torpor.Tests.Sessions.Inheritance;

// An unversioned hierarchy whose concrete root has nothing an update can set.
internal class Badge(int id)
{
    public int Id { get; } = id;
}

internal sealed class NamedBadge(int id, string name) : Badge(id)
{
    public string Name { get; set; } = name;
}

internal readonly record struct BadgeSnapshot(byte TypeTag, string? Name);

internal sealed class BadgePersistence : IEntityPersistence<Badge, int, BadgeSnapshot>
{
    private static readonly EntityShape ShapeValue = EntityShape.Create(
        TableName.From("billing", "badges"),
        ["id", "badge_kind", "name"],
        ["id"],
        versionColumn: null,
        tenantColumn: null,
        tenantProviderType: null,
        versionGenerated: false,
        mutable: true,
        rootColumnCount: 1,
        discriminatorOrdinal: 1
    );

    public static EntityShape Shape => ShapeValue;

    public static IReadOnlyList<ColumnDefinition> ColumnDefinitions { get; } =
    [
        new("id", typeof(int), isNullable: false),
        new("badge_kind", typeof(string), isNullable: false),
        new("name", typeof(string), isNullable: false),
    ];

    public static EntityAssociations Associations => EntityAssociations.None;

    public static int ConcreteTypeCount => 2;

    public static byte TypeTagOf(Badge entity) => entity is NamedBadge ? (byte)1 : (byte)0;

    public static ColumnSet UpdatableColumnsFor(byte typeTag) =>
        typeTag == 1 ? default(ColumnSet).With(2) : default;

    public static ColumnSet InsertColumnsFor(byte typeTag) => UpdatableColumnsFor(typeTag);

    public static void EnsureTenant(
        Badge entity,
        Guid tenant,
        TenantAssignment assignment,
        string operation
    ) { }

    public static void FillTenant(Badge entity, Guid tenant) { }

    public static int ReadId<TColumns>(DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap => reader.GetInt32(columns[0]);

    public static Badge Hydrate<TColumns>(DbDataReader reader, TColumns columns, int id)
        where TColumns : struct, IColumnMap =>
        reader.GetString(columns[1]) == "named"
            ? new NamedBadge(id, reader.GetString(columns[2]))
            : new Badge(id);

    public static void Refresh<TColumns>(Badge entity, DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap { }

    public static void RefreshVersion<TColumns>(Badge entity, DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap =>
        throw new InvalidOperationException("A badge has no version.");

    public static BadgeSnapshot Capture(Badge entity) =>
        new(TypeTagOf(entity), (entity as NamedBadge)?.Name);

    public static int IdOf(Badge entity) => entity.Id;

    public static ColumnSet Changes(Badge entity, in BadgeSnapshot snapshot) =>
        entity is NamedBadge named && named.Name != snapshot.Name
            ? default(ColumnSet).With(2)
            : default;

    public static void BindId(int id, ParameterSink sink) => sink.Add(id);

    public static void BindInsert(Badge entity, ParameterSink sink) =>
        BindInsertFor(TypeTagOf(entity), entity, sink);

    public static void BindInsertFor(byte typeTag, Badge entity, ParameterSink sink)
    {
        sink.Add(entity.Id);
        sink.Add(typeTag == 1 ? "named" : "plain");

        if (entity is NamedBadge named)
        {
            sink.Add(named.Name);
        }
    }

    public static void BindUpdate(
        Badge entity,
        ColumnSet changes,
        VersionWrite version,
        ParameterSink sink
    )
    {
        sink.Add(((NamedBadge)entity).Name);
        sink.Add(entity.Id);
    }

    public static void BindVersion(Badge entity, ParameterSink sink) { }

    public static bool MatchesRowVersion<TColumns>(
        Badge entity,
        DbDataReader reader,
        TColumns columns
    )
        where TColumns : struct, IColumnMap => true;

    public static void AdvanceVersion(Badge entity) { }

    public static void AcceptGeneratedVersion(Badge entity, uint version) { }

    public static void AcceptInsertedVersion(Badge entity) { }

    public static void VerifyGeneratedVersion(uint version) { }

    public static void AttachLoaders(
        Badge entity,
        AssociationLoaders loaders,
        EntityOrigin origin
    ) { }

    public static void CascadeCollections(Badge entity, CollectionCascade cascade) { }

    public static void Verify() { }
}
