using System;
using System.Data.Common;
using Torpor.Sql;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Tracking;

/// <summary>CPU-only ownership specialized once per tracker, not chosen in its inner loops.</summary>
internal interface IEntityOwnership<TEntity>
    where TEntity : class
{
    bool ChecksRows { get; }

    void Ensure(TEntity entity, TenantAssignment assignment, string operation);

    void Fill(TEntity entity);

    void VerifyRow<TColumns>(DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap;

    void Bind(ParameterSink sink);
}

internal readonly struct NoOwnership<TEntity> : IEntityOwnership<TEntity>
    where TEntity : class
{
    public bool ChecksRows => false;

    public void Ensure(TEntity entity, TenantAssignment assignment, string operation) { }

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
    public bool ChecksRows => true;

    public void Ensure(TEntity entity, TenantAssignment assignment, string operation) =>
        TPersistence.EnsureTenant(entity, tenant, assignment, operation);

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
