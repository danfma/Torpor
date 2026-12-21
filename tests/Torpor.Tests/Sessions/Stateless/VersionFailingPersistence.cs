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
/// A generated persistence whose version members throw at the step a test armed
/// (<see cref="VersionFailures"/>), as a converter of a version can (ADR-0030): before the send, while
/// the seed or the next counter is bound; after it, while the returned version is verified; and once
/// the statement applied, while what it stored is accepted.
/// </summary>
/// <typeparam name="TInner">The generated persistence every call is passed to.</typeparam>
/// <typeparam name="TEntity">The entity type.</typeparam>
/// <typeparam name="TId">The identifier type.</typeparam>
/// <typeparam name="TSnapshot">The snapshot type.</typeparam>
internal sealed class VersionFailingPersistence<TInner, TEntity, TId, TSnapshot>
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

    public static void BindInsert(TEntity entity, ParameterSink sink)
    {
        VersionFailures.Reach(VersionStep.Seed);
        TInner.BindInsert(entity, sink);
    }

    public static void BindUpdate(
        TEntity entity,
        ColumnSet changes,
        VersionWrite version,
        ParameterSink sink
    )
    {
        VersionFailures.Reach(VersionStep.NextCounter);
        TInner.BindUpdate(entity, changes, version, sink);
    }

    public static bool SupportsUpdateSlices => TInner.SupportsUpdateSlices;

    public static ColumnSliceLease BindUpdateSlices(
        ReadOnlySpan<TEntity> entities,
        Guid? tenant,
        DbParameterCollection parameters,
        IColumnArrayBinder binder
    )
    {
        VersionFailures.Reach(VersionStep.NextCounter);

        return TInner.BindUpdateSlices(entities, tenant, parameters, binder);
    }

    public static void BindVersion(TEntity entity, ParameterSink sink) =>
        TInner.BindVersion(entity, sink);

    public static bool MatchesRowVersion<TColumns>(
        TEntity entity,
        DbDataReader reader,
        TColumns columns
    )
        where TColumns : struct, IColumnMap => TInner.MatchesRowVersion(entity, reader, columns);

    public static void AdvanceVersion(TEntity entity)
    {
        VersionFailures.Reach(VersionStep.Advance);
        TInner.AdvanceVersion(entity);
    }

    public static void AcceptGeneratedVersion(TEntity entity, uint version)
    {
        VersionFailures.Reach(VersionStep.AcceptGenerated);
        TInner.AcceptGeneratedVersion(entity, version);
    }

    public static void AcceptInsertedVersion(TEntity entity)
    {
        VersionFailures.Reach(VersionStep.AcceptInserted);
        TInner.AcceptInsertedVersion(entity);
    }

    public static void VerifyGeneratedVersion(uint version)
    {
        VersionFailures.Reach(VersionStep.ReturnedVersion);
        TInner.VerifyGeneratedVersion(version);
    }

    public static void AttachLoaders(
        TEntity entity,
        AssociationLoaders loaders,
        EntityOrigin origin
    ) => TInner.AttachLoaders(entity, loaders, origin);

    public static void CascadeCollections(TEntity entity, CollectionCascade cascade) =>
        TInner.CascadeCollections(entity, cascade);

    public static void Verify() => TInner.Verify();
}

/// <summary>The steps of a write at which a version converter can throw.</summary>
internal enum VersionStep
{
    /// <summary>Binding the seed of an insert: before the send.</summary>
    Seed,

    /// <summary>Binding the next counter of an update: before the send.</summary>
    NextCounter,

    /// <summary>Verifying the version the statement returned: after the send.</summary>
    ReturnedVersion,

    /// <summary>Giving a null counter its seed once the insert applied.</summary>
    AcceptInserted,

    /// <summary>Moving a counter to the version the update wrote.</summary>
    Advance,

    /// <summary>Keeping the generated version the statement returned.</summary>
    AcceptGenerated,
}

/// <summary>
/// The step at which <see cref="VersionFailingPersistence{TInner, TEntity, TId, TSnapshot}"/> throws,
/// per asynchronous flow, so that parallel tests do not see each other's.
/// </summary>
internal static class VersionFailures
{
    private static readonly AsyncLocal<(VersionStep Step, bool OutOfMemory)?> Armed = new();

    /// <summary>Makes every arrival at <paramref name="step"/> throw, in the flow of the test.</summary>
    /// <param name="step">The step.</param>
    /// <param name="outOfMemory">Whether it throws <see cref="OutOfMemoryException"/>, which no session wraps.</param>
    public static void Arm(VersionStep step, bool outOfMemory = false) =>
        Armed.Value = (step, outOfMemory);

    /// <summary>Throws when the test armed <paramref name="step"/>.</summary>
    /// <param name="step">The step the write reached.</param>
    public static void Reach(VersionStep step)
    {
        if (Armed.Value is not { } armed || armed.Step != step)
        {
            return;
        }

        // Simulates a runtime failure that no session can wrap.
#pragma warning disable CA2201
        throw armed.OutOfMemory
            ? new OutOfMemoryException($"The version converter ran out of memory at {step}.")
            : new FormatException($"The version converter failed at {step}.");
#pragma warning restore CA2201
    }
}
