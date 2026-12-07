using System;
using Torpor.Sessions.Loading;

namespace Torpor.Sessions.Tracking;

/// <summary>The non-tenant specialization retained for existing internal callers.</summary>
internal sealed class EntityTracker<TEntity, TId, TSnapshot, TPersistence>
    : EntityTracker<TEntity, TId, TSnapshot, TPersistence, NoOwnership<TEntity>>
    where TEntity : class
    where TId : notnull, IEquatable<TId>
    where TSnapshot : struct
    where TPersistence : IEntityPersistence<TEntity, TId, TSnapshot>
{
    public EntityTracker(EntityStatements statements, int flushRank, AssociationLoaders loaders)
        : base(statements, flushRank, loaders, default)
    {
        if (TPersistence.Shape.IsTenantScoped)
        {
            throw new InvalidOperationException(
                "A tenant-scoped shape requires an ownership tracker."
            );
        }
    }
}
