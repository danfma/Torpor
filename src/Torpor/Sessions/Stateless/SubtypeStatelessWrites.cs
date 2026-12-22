using System.Collections.Generic;
using System.Data.Common;
using Torpor.Sessions.Writes;
using Torpor.Sql;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Stateless;

/// <summary>
/// The writes of a table-per-hierarchy subclass in a stateless session (ADR-0034, §3.4): satisfies
/// the invariant <see cref="StatelessWrites{TEntity}"/> of <typeparamref name="TSub"/> and admits
/// into the source of the hierarchy's root, which holds the call and writes it. It holds nothing.
/// </summary>
/// <typeparam name="TRoot">The mapped root entity type.</typeparam>
/// <typeparam name="TSub">The subclass entity type.</typeparam>
internal sealed class SubtypeStatelessWrites<TRoot, TSub>(StatelessWrites<TRoot> root)
    : StatelessWrites<TSub>
    where TRoot : class
    where TSub : class, TRoot
{
    public override StatelessWrites Target => root;

    public override int Count => root.Count;

    public override bool IsIdle => root.IsIdle;

    public override bool OutcomeUnknown => root.OutcomeUnknown;

    public override WriteKind Kind => root.Kind;

    public override PendingWrite Begin(WriteKind kind, TSub entity) => root.Begin(kind, entity);

    public override bool TryBeginCounted(
        WriteKind kind,
        IEnumerable<TSub> entities,
        int? reportedCount,
        out PendingWrite first
    ) => root.TryBeginCounted(kind, entities, reportedCount, out first);

    public override string PrepareWrite(
        in PendingWrite write,
        DbParameterCollection parameters,
        IParameterBinder binder
    ) => root.PrepareWrite(write, parameters, binder);

    public override void VerifyAffected(in PendingWrite write, int affected) =>
        root.VerifyAffected(write, affected);

    public override bool ReturnsVersion(WriteKind kind) => root.ReturnsVersion(kind);

    public override void VerifyReturnedVersion(
        in PendingWrite write,
        int affected,
        bool returned,
        uint version
    ) => root.VerifyReturnedVersion(write, affected, returned, version);

    public override void Accept() => root.Accept();

    public override void Release() => root.Release();

    // Never reached: the writes of a call come from Target, which is the root's source.
    protected override ColumnSet ChangesOf(WriteKind kind) => default;
}
