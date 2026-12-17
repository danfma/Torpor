using System;

namespace Torpor.Sessions.Loading;

/// <summary>Reads the mapped identifier of an entity without boxing.</summary>
/// <typeparam name="TEntity">The mapped entity.</typeparam>
/// <typeparam name="TId">The identifier type.</typeparam>
internal interface IEntityIdentifier<in TEntity, out TId>
    where TEntity : class
    where TId : notnull, IEquatable<TId>
{
    TId IdOf(TEntity entity);
}
