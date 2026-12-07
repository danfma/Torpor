using System;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Loading;

/// <summary>The <see cref="ICollectionOwnerKey"/> of one entity type, closed over its persistence so every call is static.</summary>
internal sealed class CollectionOwnerKey<TEntity, TId, TSnapshot, TPersistence>
    : ICollectionOwnerKey
    where TEntity : class
    where TId : notnull, IEquatable<TId>
    where TSnapshot : struct
    where TPersistence : IEntityPersistence<TEntity, TId, TSnapshot>
{
    public void Bind(object owner, ParameterSink sink) =>
        TPersistence.BindId(TPersistence.IdOf((TEntity)owner), sink);

    public object Identify(object owner) => TPersistence.IdOf((TEntity)owner);
}
