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

namespace Torpor.Tests.Sessions.ReadOnly;

/// <summary>
/// A generated persistence that logs the calls a read-only entry must not make (<c>Capture</c>,
/// <c>Changes</c>) and the one whose place a promotion fixes (<c>Refresh</c>, ADR-0032, Decision
/// 5). The log flows with the test's execution context, so parallel tests do not see each other's
/// calls.
/// </summary>
/// <typeparam name="TInner">The generated persistence every call is passed to.</typeparam>
/// <typeparam name="TEntity">The entity type.</typeparam>
/// <typeparam name="TId">The identifier type.</typeparam>
/// <typeparam name="TSnapshot">The snapshot type.</typeparam>
internal sealed class CountingPersistence<TInner, TEntity, TId, TSnapshot>
    : IEntityPersistence<TEntity, TId, TSnapshot>
    where TInner : IEntityPersistence<TEntity, TId, TSnapshot>
    where TEntity : class
    where TId : notnull, IEquatable<TId>
    where TSnapshot : struct
{
    public static EntityShape Shape => TInner.Shape;

    public static IReadOnlyList<ColumnDefinition> ColumnDefinitions => TInner.ColumnDefinitions;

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
        where TColumns : struct, IColumnMap
    {
        var entity = TInner.Hydrate(reader, columns, id);

        PersistenceLog.RecordHydrated(entity);

        return entity;
    }

    public static void Refresh<TColumns>(TEntity entity, DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap
    {
        PersistenceLog.Record($"Refresh {TInner.IdOf(entity)}");
        TInner.Refresh(entity, reader, columns);
    }

    public static void RefreshVersion<TColumns>(
        TEntity entity,
        DbDataReader reader,
        TColumns columns
    )
        where TColumns : struct, IColumnMap
    {
        PersistenceLog.Record($"RefreshVersion {TInner.IdOf(entity)}");
        TInner.RefreshVersion(entity, reader, columns);
    }

    public static TSnapshot Capture(TEntity entity)
    {
        PersistenceLog.Record($"Capture {TInner.IdOf(entity)}");

        return TInner.Capture(entity);
    }

    public static TId IdOf(TEntity entity) => TInner.IdOf(entity);

    public static ColumnSet Changes(TEntity entity, in TSnapshot snapshot)
    {
        PersistenceLog.Record($"Changes {TInner.IdOf(entity)}");
        PersistenceLog.NotifyChanges(entity);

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

    public static bool SupportsUpdateSlices => TInner.SupportsUpdateSlices;

    public static ColumnSliceLease BindUpdateSlices(
        ReadOnlySpan<TEntity> entities,
        Guid? tenant,
        DbParameterCollection parameters,
        IColumnArrayBinder binder
    ) => TInner.BindUpdateSlices(entities, tenant, parameters, binder);

    public static void BindVersion(TEntity entity, ParameterSink sink) =>
        TInner.BindVersion(entity, sink);

    public static bool MatchesRowVersion<TColumns>(
        TEntity entity,
        DbDataReader reader,
        TColumns columns
    )
        where TColumns : struct, IColumnMap => TInner.MatchesRowVersion(entity, reader, columns);

    public static void AdvanceVersion(TEntity entity) => TInner.AdvanceVersion(entity);

    public static void AcceptGeneratedVersion(TEntity entity, uint version) =>
        TInner.AcceptGeneratedVersion(entity, version);

    public static void AcceptInsertedVersion(TEntity entity) =>
        TInner.AcceptInsertedVersion(entity);

    public static void VerifyGeneratedVersion(uint version) =>
        TInner.VerifyGeneratedVersion(version);

    public static void AttachLoaders(
        TEntity entity,
        AssociationLoaders loaders,
        EntityOrigin origin
    ) => TInner.AttachLoaders(entity, loaders, origin);

    public static void CascadeCollections(TEntity entity, CollectionCascade cascade)
    {
        PersistenceLog.NotifyCascade(entity);
        TInner.CascadeCollections(entity, cascade);
    }

    public static void Verify() => TInner.Verify();
}

/// <summary>The calls a <see cref="CountingPersistence{TInner, TEntity, TId, TSnapshot}"/> logged for the calling test.</summary>
internal static class PersistenceLog
{
    private static readonly AsyncLocal<List<string>?> Calls = new();
    private static readonly AsyncLocal<List<object>?> Hydrated = new();
    private static readonly AsyncLocal<Action<object>?> ChangesHook = new();
    private static readonly AsyncLocal<Action<object>?> CascadeHook = new();

    /// <summary>Starts a new log for the calling test and returns it.</summary>
    public static List<string> Start() => Calls.Value = [];

    /// <summary>Starts capturing hydrated instances for the calling test and returns the list.</summary>
    public static List<object> CaptureHydrated() => Hydrated.Value = [];

    /// <summary>Installs a callback invoked on each <c>Changes</c> call for the calling test.</summary>
    public static void OnChanges(Action<object>? callback) => ChangesHook.Value = callback;

    /// <summary>Installs a callback invoked on each <c>CascadeCollections</c> call for the calling test.</summary>
    public static void OnCascade(Action<object>? callback) => CascadeHook.Value = callback;

    public static void Record(string call) => Calls.Value?.Add(call);

    public static void RecordHydrated(object entity) => Hydrated.Value?.Add(entity);

    public static void NotifyChanges(object entity) => ChangesHook.Value?.Invoke(entity);

    public static void NotifyCascade(object entity) => CascadeHook.Value?.Invoke(entity);
}
