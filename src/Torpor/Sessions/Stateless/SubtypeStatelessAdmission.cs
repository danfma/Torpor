using System.Collections.Generic;
using Torpor.Sessions.Writes;

namespace Torpor.Sessions.Stateless;

/// <summary>
/// Admits the entities of a table-per-hierarchy subclass into the source of the hierarchy's root,
/// which holds the call and writes it (ADR-0034, §3.4). It holds nothing.
/// </summary>
/// <typeparam name="TRoot">The mapped root entity type.</typeparam>
/// <typeparam name="TSub">The subclass entity type.</typeparam>
internal sealed class SubtypeStatelessAdmission<TRoot, TSub>(StatelessWrites<TRoot> root)
    : IStatelessAdmission<TSub>
    where TRoot : class
    where TSub : class, TRoot
{
    public StatelessWrites Target => root;

    public PendingWrite Begin(WriteKind kind, TSub entity) => root.Begin(kind, entity);

    public bool TryBeginMany(WriteKind kind, IEnumerable<TSub> entities, out PendingWrite first) =>
        root.TryBeginFrom(kind, entities, out first);
}
