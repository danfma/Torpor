using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Threading;
using Torpor.Sessions;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Loading;
using Torpor.Sql;
using Torpor.Sql.Binding;

namespace Torpor.Tests.Sessions.Stateless;

/// <summary>
/// A generated persistence whose members that accept what a statement stored throw, as a converter of
/// a version can once the statement ran (ADR-0030): a write that applied but cannot be accepted.
/// </summary>
/// <typeparam name="TInner">The generated persistence every call is passed to.</typeparam>
/// <typeparam name="TEntity">The entity type.</typeparam>
/// <typeparam name="TId">The identifier type.</typeparam>
/// <typeparam name="TSnapshot">The snapshot type.</typeparam>
internal sealed class AcceptFailingPersistence<TInner, TEntity, TId, TSnapshot>
    : IEntityPersistence<TEntity, TId, TSnapshot>
    where TInner : IEntityPersistence<TEntity, TId, TSnapshot>
    where TEntity : class
    where TId : notnull, IEquatable<TId>
    where TSnapshot : struct
{
    public static EntityShape Shape => TInner.Shape;

    public static EntityAssociations Associations => TInner.Associations;

    public static void FillTenant(TEntity entity, Guid tenant) => TInner.FillTenant(entity, tenant);

    public static void EnsureTenant(
        TEntity entity,
        Guid tenant,
        TenantAssignment assignment,
        string operation
    ) => TInner.EnsureTenant(entity, tenant, assignment, operation);

    public static TId ReadId<TColumns>(DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap => TInner.ReadId(reader, columns);

    public static TEntity Hydrate<TColumns>(DbDataReader reader, TColumns columns, TId id)
        where TColumns : struct, IColumnMap => TInner.Hydrate(reader, columns, id);

    public static void Refresh<TColumns>(TEntity entity, DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap
    {
        TInner.Refresh(entity, reader, columns);
    }

    public static void RefreshVersion<TColumns>(
        TEntity entity,
        DbDataReader reader,
        TColumns columns
    )
        where TColumns : struct, IColumnMap
    {
        TInner.RefreshVersion(entity, reader, columns);
    }

    public static TSnapshot Capture(TEntity entity)
    {
        return TInner.Capture(entity);
    }

    public static TId IdOf(TEntity entity) => TInner.IdOf(entity);

    public static ColumnSet Changes(TEntity entity, in TSnapshot snapshot)
    {
        return TInner.Changes(entity, snapshot);
    }

    public static void BindId(TId id, ParameterSink sink) => TInner.BindId(id, sink);

    public static void BindInsert(TEntity entity, ParameterSink sink) =>
        TInner.BindInsert(entity, sink);

    public static void BindUpdate(
        TEntity entity,
        ColumnSet changes,
        VersionWrite version,
        ParameterSink sink
    ) => TInner.BindUpdate(entity, changes, version, sink);

    public static void BindVersion(TEntity entity, ParameterSink sink) =>
        TInner.BindVersion(entity, sink);

    public static bool MatchesRowVersion<TColumns>(
        TEntity entity,
        DbDataReader reader,
        TColumns columns
    )
        where TColumns : struct, IColumnMap => TInner.MatchesRowVersion(entity, reader, columns);

    public static void AdvanceVersion(TEntity entity) =>
        throw new FormatException("The version converter failed to accept the version.");

    public static void AcceptGeneratedVersion(TEntity entity, uint version) =>
        throw new FormatException("The version converter failed to accept the version.");

    public static void AttachLoaders(
        TEntity entity,
        AssociationLoaders loaders,
        EntityOrigin origin
    ) => TInner.AttachLoaders(entity, loaders, origin);

    public static void CascadeCollections(TEntity entity, CollectionCascade cascade) =>
        TInner.CascadeCollections(entity, cascade);

    public static void Verify() => TInner.Verify();
}
