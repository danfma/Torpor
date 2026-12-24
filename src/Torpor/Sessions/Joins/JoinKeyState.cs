using System;
using System.Collections.Generic;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Joins;

/// <summary>What a session knows of the join rows behind one owning bag (ADR-0035, Decision 2).</summary>
/// <typeparam name="TTargetId">The identifier of the target.</typeparam>
internal sealed class JoinKeyState<TTargetId>(Action<TTargetId, ParameterSink> bind) : IJoinKeys
    where TTargetId : notnull, IEquatable<TTargetId>
{
    /// <summary>The links the database holds; <see langword="null"/> while they are unknown.</summary>
    public HashSet<TTargetId>? Snapshot;

    /// <summary>Links queued for targets whose instance was evicted since.</summary>
    public HashSet<TTargetId>? PendingInsertIds;

    /// <summary>Added while the owner was read-only: no row links them.</summary>
    public HashSet<TTargetId>? UnwrittenIds;

    /// <summary>Removed while the owner was read-only: their rows remain.</summary>
    public HashSet<TTargetId>? UnlinkedIds;

    /// <summary>What <see cref="Snapshot"/> becomes once the writes of this flush are accepted.</summary>
    public HashSet<TTargetId>? Next;

    /// <summary>Whether this flush writes a link of the collection.</summary>
    public bool Writes;

    /// <summary>The links a flush inserts; <see langword="null"/> until there is one.</summary>
    public List<TTargetId>? Inserting;

    /// <summary>The links a flush deletes; <see langword="null"/> until there is one.</summary>
    public List<TTargetId>? Deleting;

    // A position is bound only for a write recorded from these lists.
    public void BindInsert(int position, ParameterSink sink) => bind(Inserting![position], sink);

    public void BindDelete(int position, ParameterSink sink) => bind(Deleting![position], sink);
}
