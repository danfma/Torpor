using System;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Tracking;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Loading;

/// <summary>The <see cref="ICollectionOwnerKey"/> of one entity type, closed over its persistence so every call is static.</summary>
internal sealed class CollectionOwnerKey<TEntity, TId, TSnapshot, TPersistence, TOwnership>(
    TOwnership ownership
) : ICollectionOwnerKey
    where TEntity : class
    where TId : notnull, IEquatable<TId>
    where TSnapshot : struct
    where TPersistence : IEntityPersistence<TEntity, TId, TSnapshot>
    where TOwnership : struct, IEntityOwnership<TEntity>
{
    public void Bind(object owner, ParameterSink sink)
    {
        ownership.Ensure((TEntity)owner, TenantAssignment.Verify, TenantOperations.CollectionLoad);
        BindForInsert(owner, sink);
    }

    public void BindForInsert(object owner, ParameterSink sink) =>
        TPersistence.BindId(TPersistence.IdOf((TEntity)owner), sink);

    public object Identify(object owner) => TPersistence.IdOf((TEntity)owner);
}
