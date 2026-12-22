using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using Torpor.Sessions;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Loading;
using Torpor.Sql;
using Torpor.Sql.Binding;

namespace Torpor.Npgsql.Scenarios.Inheritance.Associations;

internal sealed record RowSnapshot(object?[] Values);

internal readonly record struct TableSnapshot(RowSnapshot Row);

/// <summary>
/// Hand-written persistence over a <see cref="ITableMap{TEntity,TId}"/>, flat or table-per-hierarchy:
/// it follows the runtime contract generated persistence follows, without reflection over members.
/// </summary>
internal sealed class TablePersistence<TEntity, TId, TMap>
    : IEntityPersistence<TEntity, TId, TableSnapshot>
    where TEntity : class, IVersionedRow<TId>
    where TId : notnull, IEquatable<TId>
    where TMap : ITableMap<TEntity, TId>
{
    // Every test table has its version second.
    private const int VersionOrdinal = 1;

    public static EntityShape Shape => TMap.Shape;

    public static EntityAssociations Associations => TMap.Associations;

    public static int ConcreteTypeCount => TMap.ConcreteTypes.Length;

    public static byte TypeTagOf(TEntity entity)
    {
        var tag = Array.IndexOf(TMap.ConcreteTypes, entity.GetType());

        return tag >= 0
            ? (byte)tag
            : throw new InvalidOperationException(
                $"Unmapped CLR subtype '{entity.GetType().FullName}' of '{typeof(TEntity).FullName}'."
            );
    }

    public static bool IsInstanceOfTag(TEntity entity, byte expectedTag) =>
        TMap.ConcreteTypes[expectedTag] == entity.GetType();

    public static ColumnSet UpdatableColumnsFor(byte typeTag)
    {
        var columns = default(ColumnSet);

        for (var ordinal = 0; ordinal < Shape.ColumnCount; ordinal++)
        {
            if (
                TMap.Columns[ordinal] is { } column
                && column.DeclaredBy.IsAssignableFrom(TMap.ConcreteTypes[typeTag])
            )
            {
                columns = columns.With(ordinal);
            }
        }

        if (Shape.TenantOrdinal >= 0)
        {
            return Without(columns, Shape.TenantOrdinal);
        }

        return columns;
    }

    public static ColumnSet InsertColumnsFor(byte typeTag)
    {
        var columns = UpdatableColumnsFor(typeTag);

        return Shape.TenantOrdinal >= 0 ? columns.With(Shape.TenantOrdinal) : columns;
    }

    public static void EnsureTenant(
        TEntity entity,
        Guid tenant,
        TenantAssignment assignment,
        string operation
    )
    {
        if (Shape.TenantOrdinal < 0)
        {
            return;
        }

        var held = TMap.TenantOf(entity);

        if (held == Guid.Empty && (assignment & TenantAssignment.AcceptUnset) != 0)
        {
            return;
        }

        if (held != tenant)
        {
            throw new TenantMismatchException(typeof(TEntity), entity.Id, operation);
        }
    }

    public static void FillTenant(TEntity entity, Guid tenant)
    {
        if (Shape.TenantOrdinal >= 0 && TMap.TenantOf(entity) == Guid.Empty)
        {
            TMap.SetTenant(entity, tenant);
        }
    }

    public static TId ReadId<TColumns>(DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap => TMap.ReadId(reader, columns);

    public static TEntity Hydrate<TColumns>(DbDataReader reader, TColumns columns, TId id)
        where TColumns : struct, IColumnMap
    {
        var entity = TMap.Create(TagOfRow(reader, columns, id), id);

        Refresh(entity, reader, columns);

        return entity;
    }

    public static void Refresh<TColumns>(TEntity entity, DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap
    {
        if (Shape.DiscriminatorOrdinal >= 0)
        {
            VerifyTypeTag(reader, columns, entity.Id, TypeTagOf(entity), entity.GetType());
        }

        for (var ordinal = 0; ordinal < Shape.ColumnCount; ordinal++)
        {
            if (TMap.Columns[ordinal] is { } column && column.DeclaredBy.IsInstanceOfType(entity))
            {
                column.Load(entity, reader, columns[ordinal]);
            }
        }

        RefreshVersion(entity, reader, columns);
    }

    public static void RefreshVersion<TColumns>(
        TEntity entity,
        DbDataReader reader,
        TColumns columns
    )
        where TColumns : struct, IColumnMap =>
        entity.Version = reader.GetInt32(columns[VersionOrdinal]);

    public static void VerifyTypeTag<TColumns>(
        DbDataReader reader,
        TColumns columns,
        TId id,
        byte expectedTag,
        Type expectedType
    )
        where TColumns : struct, IColumnMap
    {
        var ordinal = columns[Shape.DiscriminatorOrdinal];
        var actual = reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

        if (!string.Equals(actual, TMap.Kinds[expectedTag], StringComparison.Ordinal))
        {
            throw new WrongClassException(typeof(TEntity), expectedType, id, actual);
        }
    }

    public static TableSnapshot Capture(TEntity entity)
    {
        var values = new object?[Shape.ColumnCount];

        for (var ordinal = 0; ordinal < values.Length; ordinal++)
        {
            if (TMap.Columns[ordinal] is { } column && column.DeclaredBy.IsInstanceOfType(entity))
            {
                values[ordinal] = column.Get(entity);
            }
        }

        return new TableSnapshot(new RowSnapshot(values));
    }

    public static TId IdOf(TEntity entity) => entity.Id;

    public static ColumnSet Changes(TEntity entity, in TableSnapshot snapshot)
    {
        var changes = default(ColumnSet);

        foreach (var ordinal in UpdatableColumnsFor(TypeTagOf(entity)))
        {
            if (!Equals(TMap.Columns[ordinal]!.Get(entity), snapshot.Row.Values[ordinal]))
            {
                changes = changes.With(ordinal);
            }
        }

        return changes;
    }

    public static void BindId(TId id, ParameterSink sink) => TMap.BindId(id, sink);

    public static void BindInsert(TEntity entity, ParameterSink sink) =>
        BindInsertFor(TypeTagOf(entity), entity, sink);

    public static void BindInsertFor(byte typeTag, TEntity entity, ParameterSink sink)
    {
        var inserted = InsertColumnsFor(typeTag);
        var keyBound = false;

        for (var ordinal = 0; ordinal < Shape.ColumnCount; ordinal++)
        {
            if (Shape.KeyOrdinals.Contains(ordinal))
            {
                if (!keyBound)
                {
                    TMap.BindId(entity.Id, sink);
                    keyBound = true;
                }
            }
            else if (ordinal == VersionOrdinal)
            {
                sink.Add(entity.Version);
            }
            else if (ordinal == Shape.DiscriminatorOrdinal)
            {
                sink.Add(TMap.Kinds[typeTag]);
            }
            else if (inserted.Contains(ordinal))
            {
                TMap.Columns[ordinal]!.Bind(entity, sink);
            }
        }
    }

    public static void BindUpdate(
        TEntity entity,
        ColumnSet changes,
        VersionWrite version,
        ParameterSink sink
    )
    {
        foreach (var ordinal in changes)
        {
            TMap.Columns[ordinal]!.Bind(entity, sink);
        }

        if (version == VersionWrite.Checked)
        {
            sink.Add(entity.Version + 1);
        }

        TMap.BindId(entity.Id, sink);

        if (version == VersionWrite.Checked)
        {
            sink.Add(entity.Version);
        }
    }

    public static void BindVersion(TEntity entity, ParameterSink sink) => sink.Add(entity.Version);

    public static bool MatchesRowVersion<TColumns>(
        TEntity entity,
        DbDataReader reader,
        TColumns columns
    )
        where TColumns : struct, IColumnMap =>
        entity.Version == reader.GetInt32(columns[VersionOrdinal]);

    public static void AdvanceVersion(TEntity entity) => entity.Version++;

    public static void AcceptGeneratedVersion(TEntity entity, uint version) { }

    public static void AcceptInsertedVersion(TEntity entity) { }

    public static void VerifyGeneratedVersion(uint version) { }

    public static void AttachLoaders(
        TEntity entity,
        AssociationLoaders loaders,
        EntityOrigin origin
    ) => TMap.AttachLoaders(entity, loaders, origin);

    public static void CascadeCollections(TEntity entity, CollectionCascade cascade) =>
        TMap.CascadeCollections(entity, cascade);

    public static void Verify() { }

    private static int TagOfRow<TColumns>(DbDataReader reader, TColumns columns, TId id)
        where TColumns : struct, IColumnMap
    {
        if (Shape.DiscriminatorOrdinal < 0)
        {
            return 0;
        }

        var ordinal = columns[Shape.DiscriminatorOrdinal];
        var kind = reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);
        var tag = Array.IndexOf(TMap.Kinds, kind);

        return tag >= 0
            ? tag
            : throw new WrongClassException(typeof(TEntity), expectedType: null, id, kind);
    }

    private static ColumnSet Without(ColumnSet columns, int excluded)
    {
        var kept = default(ColumnSet);

        foreach (var ordinal in columns)
        {
            if (ordinal != excluded)
            {
                kept = kept.With(ordinal);
            }
        }

        return kept;
    }
}
