using System;
using System.Collections.Generic;
using System.Data.Common;
using Torpor.Sessions;
using Torpor.Sessions.Associations;
using Torpor.Sql;
using Torpor.Sql.Binding;

namespace Torpor.Tests.Sessions.SchemaModelFixtures;

/// <summary>
/// What a test declares of the table of <typeparamref name="TEntity"/>. Each test names its own
/// entity types, so these statics are never shared between tests.
/// </summary>
internal static class Declared<TEntity>
{
    public static string Table { get; set; } = "";

    public static string? Schema { get; set; }

    /// <summary>The discriminator column, which makes the entity the root of a hierarchy.</summary>
    public static string? Discriminator { get; set; }

    public static string[] Columns { get; set; } = ["id"];

    public static string[] Key { get; set; } = ["id"];

    public static string? Tenant { get; set; }

    public static EntityAssociations Associations { get; set; } = EntityAssociations.None;

    /// <summary>Empty is a hand-written persistence that describes no column (ADR-0029).</summary>
    public static ColumnDefinition[] Definitions { get; set; } = [];

    public static string? Version { get; set; }

    public static bool VersionGenerated { get; set; }
}

internal readonly record struct DeclaredSnapshot;

/// <summary>A hand-written persistence that only describes a table and its associations.</summary>
internal sealed class DeclaredPersistence<TEntity>
    : IEntityPersistence<TEntity, int, DeclaredSnapshot>
    where TEntity : class, new()
{
    public static EntityShape Shape
    {
        get
        {
            var columns = Declared<TEntity>.Columns;
            var discriminator = Array.IndexOf(columns, Declared<TEntity>.Discriminator);

            return EntityShape.Create(
                Declared<TEntity>.Schema is { } schema
                    ? TableName.From(schema, Declared<TEntity>.Table)
                    : TableName.From(Declared<TEntity>.Table),
                columns,
                Declared<TEntity>.Key,
                Declared<TEntity>.Version,
                Declared<TEntity>.Tenant,
                Declared<TEntity>.Tenant is null ? null : typeof(Guid),
                Declared<TEntity>.VersionGenerated,
                mutable: true,
                rootColumnCount: discriminator < 0 ? columns.Length : discriminator,
                discriminatorOrdinal: discriminator
            );
        }
    }

    public static IReadOnlyList<ColumnDefinition> ColumnDefinitions =>
        Declared<TEntity>.Definitions;

    public static EntityAssociations Associations => Declared<TEntity>.Associations;

    public static void FillTenant(TEntity entity, Guid tenant) { }

    public static void EnsureTenant(
        TEntity entity,
        Guid tenant,
        TenantAssignment assignment,
        string operation
    ) { }

    public static int ReadId<TColumns>(DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap => 0;

    public static TEntity Hydrate<TColumns>(DbDataReader reader, TColumns columns, int id)
        where TColumns : struct, IColumnMap => new();

    public static DeclaredSnapshot Capture(TEntity entity) => default;

    public static int IdOf(TEntity entity) => 0;

    public static ColumnSet Changes(TEntity entity, in DeclaredSnapshot snapshot) => default;

    public static void BindId(int id, ParameterSink sink) { }

    public static void BindInsert(TEntity entity, ParameterSink sink) { }

    public static void BindUpdate(
        TEntity entity,
        ColumnSet changes,
        VersionWrite version,
        ParameterSink sink
    ) { }

    public static void BindVersion(TEntity entity, ParameterSink sink) { }

    public static void Refresh<TColumns>(TEntity entity, DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap { }

    public static void RefreshVersion<TColumns>(
        TEntity entity,
        DbDataReader reader,
        TColumns columns
    )
        where TColumns : struct, IColumnMap { }

    public static bool MatchesRowVersion<TColumns>(
        TEntity entity,
        DbDataReader reader,
        TColumns columns
    )
        where TColumns : struct, IColumnMap => true;

    public static void AdvanceVersion(TEntity entity) { }

    public static void AcceptGeneratedVersion(TEntity entity, uint version) { }

    public static void AcceptInsertedVersion(TEntity entity) { }

    public static void VerifyGeneratedVersion(uint version) { }

    public static void AttachLoaders(
        TEntity entity,
        Torpor.Sessions.Loading.AssociationLoaders loaders,
        EntityOrigin origin
    ) { }

    public static void CascadeCollections(
        TEntity entity,
        Torpor.Sessions.Collections.CollectionCascade cascade
    ) { }

    public static void Verify() { }

    /// <summary>Every column, as a concrete type of a hierarchy that has them all would insert.</summary>
    public static ColumnSet InsertColumnsFor(byte typeTag)
    {
        var columns = default(ColumnSet);

        for (var ordinal = 0; ordinal < Declared<TEntity>.Columns.Length; ordinal++)
        {
            columns = columns.With(ordinal);
        }

        return columns;
    }
}
