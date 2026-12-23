using System;
using System.Collections.Generic;
using System.Data.Common;
using Torpor.Sessions;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Loading;
using Torpor.Sql;
using Torpor.Sql.Binding;

namespace Torpor.Npgsql.Scenarios.Inheritance.Associations;

/// <summary>A test entity: every table has an identifier and a counter version.</summary>
internal interface IVersionedRow<out TId>
{
    TId Id { get; }

    int Version { get; set; }
}

/// <summary>What a test table says about itself; <see cref="TablePersistence{TEntity,TId,TMap}"/> does the rest.</summary>
internal interface ITableMap<TEntity, TId>
    where TEntity : class, IVersionedRow<TId>
    where TId : notnull, IEquatable<TId>
{
    static abstract EntityShape Shape { get; }

    /// <summary>The columns of the shape in ordinal order, without the keys, version and discriminator.</summary>
    static abstract TableColumn<TEntity>?[] Columns { get; }

    static abstract EntityAssociations Associations { get; }

    /// <summary>The concrete types in type tag order; the entity type alone for a flat table.</summary>
    static abstract Type[] ConcreteTypes { get; }

    static virtual int VersionOrdinal => 1;

    /// <summary>The discriminator value of each concrete type; empty for a flat table.</summary>
    static virtual string[] Kinds => [];

    static abstract TId ReadId<TColumns>(DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap;

    static abstract void BindId(TId id, ParameterSink sink);

    static abstract TEntity Create(int typeTag, TId id);

    static virtual Guid TenantOf(TEntity entity) => Guid.Empty;

    static virtual void SetTenant(TEntity entity, Guid tenant) { }

    static virtual void AttachLoaders(
        TEntity entity,
        AssociationLoaders loaders,
        EntityOrigin origin
    ) { }

    static virtual void CascadeCollections(TEntity entity, CollectionCascade cascade) { }
}
