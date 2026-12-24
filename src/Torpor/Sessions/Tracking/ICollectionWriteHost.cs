using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Tracking;

/// <summary>
/// Non-generic host callbacks implemented by <see cref="EntityTracker{TEntity, TId, TSnapshot, TPersistence, TOwnership}"/>
/// for <see cref="ElementCollectionWriteSource"/> (ADR-0036) and the join writes (ADR-0035).
/// </summary>
internal interface ICollectionWriteHost
{
    EntityAssociations Associations { get; }

    EntityStatements Statements { get; }

    ICollectionOwnerKey OwnerKey { get; }

    bool IsRemovedAt(int entryIndex);

    bool IsReadOnlyAt(int entryIndex);

    void ThrowIfIdentifierAltered(int entryIndex);

    void EnsureOwnership(int entryIndex);

    void BindTenant(ParameterSink sink);

    object EntityAt(int entryIndex);
}
