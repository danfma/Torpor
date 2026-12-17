using System;
using System.Data.Common;
using Torpor.Sql;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Tracking;

/// <summary>CPU-only ownership specialized once per tracker, not chosen in its inner loops.</summary>
internal interface IEntityOwnership<TEntity>
    where TEntity : class
{
    /// <summary>Gets whether the type carries a tenant predicate, so its writes name the tenant and its members are verified.</summary>
    bool HasTenantPredicate { get; }

    /// <summary>Gets the tenant identifier bound as a query predicate parameter, or <see langword="null"/> when un-scoped.</summary>
    Guid? TenantParameter { get; }

    void Ensure(TEntity entity, TenantAssignment assignment, string operation);

    /// <summary>The non-throwing twin of verifying <paramref name="entity"/>'s tenant: whether it belongs to the session's tenant.</summary>
    bool IsOwned(TEntity entity);

    void Fill(TEntity entity);

    void VerifyRow<TColumns>(DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap;

    void Bind(ParameterSink sink);
}

internal readonly struct NoOwnership<TEntity> : IEntityOwnership<TEntity>
    where TEntity : class
{
    public bool HasTenantPredicate => false;

    public Guid? TenantParameter => null;

    public void Ensure(TEntity entity, TenantAssignment assignment, string operation) { }

    public bool IsOwned(TEntity entity) => true;

    public void Fill(TEntity entity) { }

    public void VerifyRow<TColumns>(DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap { }

    public void Bind(ParameterSink sink) { }
}

internal readonly struct ColumnOwnership<TEntity, TId, TSnapshot, TPersistence>(Guid tenant)
    : IEntityOwnership<TEntity>
    where TEntity : class
    where TId : notnull, IEquatable<TId>
    where TSnapshot : struct
    where TPersistence : IEntityPersistence<TEntity, TId, TSnapshot>
{
    public bool HasTenantPredicate => true;

    public Guid? TenantParameter => tenant;

    public void Ensure(TEntity entity, TenantAssignment assignment, string operation) =>
        TPersistence.EnsureTenant(entity, tenant, assignment, operation);

    public bool IsOwned(TEntity entity)
    {
        try
        {
            TPersistence.EnsureTenant(
                entity,
                tenant,
                TenantAssignment.Verify,
                TenantOperations.CollectionLoad
            );

            return true;
        }
        catch (TenantMismatchException)
        {
            return false;
        }
    }

    public void Fill(TEntity entity) => TPersistence.FillTenant(entity, tenant);

    public void VerifyRow<TColumns>(DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap
    {
        var ordinal = columns[TPersistence.Shape.TenantOrdinal];

        if (reader.IsDBNull(ordinal) || reader.GetGuid(ordinal) != tenant)
        {
            // Before reading a key: a duplicate tracked/staged key must not conceal a foreign row.
            throw new TenantMismatchException(typeof(TEntity), null, TenantOperations.RowAdmission);
        }
    }

    public void Bind(ParameterSink sink) => sink.Add(tenant);
}
