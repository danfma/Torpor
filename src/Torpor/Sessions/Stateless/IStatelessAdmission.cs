using System.Collections.Generic;
using Torpor.Sessions.Writes;

namespace Torpor.Sessions.Stateless;

/// <summary>What admits writes of one entity type, without the type.</summary>
internal interface IStatelessAdmission
{
    /// <summary>Gets the source that holds and writes what this admits.</summary>
    StatelessWrites Target { get; }
}

/// <summary>
/// How a stateless session admits the entities of one type into a call, apart from how the call is
/// written: a subclass of a hierarchy admits here and is written by the source of its root
/// (ADR-0034, §3.4).
/// </summary>
/// <typeparam name="TEntity">The entity type.</typeparam>
internal interface IStatelessAdmission<TEntity> : IStatelessAdmission
    where TEntity : class
{
    /// <inheritdoc cref="StatelessWrites{TEntity}.Begin"/>
    PendingWrite Begin(WriteKind kind, TEntity entity);

    /// <inheritdoc cref="StatelessWrites{TEntity}.TryBeginMany"/>
    bool TryBeginMany(WriteKind kind, IEnumerable<TEntity> entities, out PendingWrite first);
}
