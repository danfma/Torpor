using System;
using System.Collections.Generic;
using System.Data.Common;
using Torpor.Diagnostics;
using Torpor.Sessions.Tracking;
using Torpor.Sessions.Writes;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Joins;

/// <summary>
/// The join writes of one flush (ADR-0035, Decision 3): flat lists the cascade pass appends to, one
/// per write kind, so no entry of a tracker carries them. One instance per session, created by the
/// first flush that changes an owning many-to-many collection or
/// deletes its owner.
/// </summary>
internal sealed class JoinWriteSource : WriteSource, IJoinWriteRecorder
{
    private readonly List<JoinWrite> _ownerDeletes = [];
    private readonly List<JoinWrite> _pairDeletes = [];
    private readonly List<JoinWrite> _pairInserts = [];

    /// <summary>Gets whether a flush holds join writes it has not accepted or rejected.</summary>
    public bool HasWrites =>
        _ownerDeletes.Count > 0 || _pairDeletes.Count > 0 || _pairInserts.Count > 0;

    public void DeleteByOwner(in JoinOwner owner) =>
        _ownerDeletes.Add(new JoinWrite(owner, Keys: null, Position: 0));

    public void Delete(in JoinOwner owner, IJoinKeys keys, int position) =>
        _pairDeletes.Add(new JoinWrite(owner, keys, position));

    public void Insert(in JoinOwner owner, IJoinKeys keys, int position) =>
        _pairInserts.Add(new JoinWrite(owner, keys, position));

    /// <summary>Tells whether the flush holds a write of the links of one owner.</summary>
    public bool IsWriting(object owner) =>
        Holds(_ownerDeletes, owner) || Holds(_pairDeletes, owner) || Holds(_pairInserts, owner);

    private static bool Holds(List<JoinWrite> list, object owner)
    {
        foreach (var write in list)
        {
            if (ReferenceEquals(write.Owner.Host.EntityAt(write.Owner.EntryIndex), owner))
            {
                return true;
            }
        }

        return false;
    }

    public void Clear()
    {
        _ownerDeletes.Clear();
        _pairDeletes.Clear();
        _pairInserts.Clear();
    }

    public PendingWrite NextWrite(WriteKind kind, int start)
    {
        var list = ListFor(kind);

        if (start >= list.Count)
        {
            return default;
        }

        var owner = list[start].Owner;

        if (!owner.IsAdded)
        {
            owner.Host.ThrowIfIdentifierAltered(owner.EntryIndex);
        }

        return new PendingWrite(this, start, kind, default);
    }

    public bool HasWrite(WriteKind kind, int start) => start < ListFor(kind).Count;

    public override string PrepareWrite(
        in PendingWrite write,
        DbParameterCollection parameters,
        IParameterBinder binder
    )
    {
        var item = ListFor(write.Kind)[write.Index];
        var owner = item.Owner;
        var host = owner.Host;

        host.EnsureOwnership(owner.EntryIndex);

        var statements = host.Statements.Joins[owner.JoinIndex];
        var entity = host.EntityAt(owner.EntryIndex);
        var sink = new ParameterSink(parameters, binder);

        if (write.Kind == WriteKind.JoinDeleteByOwner)
        {
            host.OwnerKey.BindForInsert(entity, sink);
            host.BindTenant(sink);

            return statements.DeleteByOwner;
        }

        BindPair(in item, write.Kind, entity, statements, parameters, binder);
        host.BindTenant(sink);

        return write.Kind == WriteKind.JoinDelete ? statements.Delete : statements.Insert;
    }

    public override void VerifyAffected(in PendingWrite write, int affected)
    {
        if (write.Kind != WriteKind.JoinDelete)
        {
            return;
        }

        var owner = _pairDeletes[write.Index].Owner;

        if (affected == 1)
        {
            return;
        }

        if (affected == 0)
        {
            var id = owner.Host.OwnerKey.Identify(owner.Host.EntityAt(owner.EntryIndex));

            throw TorporTelemetry.Raised(
                new StaleObjectStateException(owner.OwnerType, id),
                owner.OwnerType
            );
        }

        throw new InvalidOperationException(
            $"The delete of a link of '{owner.OwnerType.FullName}' reported {affected} rows instead of 1."
        );
    }

    public override bool ReturnsVersion(WriteKind kind) => false;

    public override void VerifyReturnedVersion(
        in PendingWrite write,
        int affected,
        bool returned,
        uint version
    ) => throw new InvalidOperationException("A join write never returns a generated version.");

    // A column both keys map is written once, and both must hold the same value (ADR-0035).
    private static void BindPair(
        in JoinWrite item,
        WriteKind kind,
        object entity,
        JoinStatements statements,
        DbParameterCollection parameters,
        IParameterBinder binder
    )
    {
        var check = statements.SharedOwnerLeaves is { } shared
            ? new SharedOwnerKeyCheck(shared).Start(binder)
            : null;

        var sink = new ParameterSink(parameters, check ?? binder);

        item.Owner.Host.OwnerKey.BindForInsert(entity, sink);
        check?.BeginCompared();

        if (kind == WriteKind.JoinDelete)
        {
            item.Keys!.BindDelete(item.Position, sink);
        }
        else
        {
            item.Keys!.BindInsert(item.Position, sink);
        }

        if (check is { Matches: false })
        {
            throw new InvalidOperationException(
                $"A link of '{item.Owner.OwnerType.FullName}' with identifier '{item.Owner.Host.OwnerKey.Identify(entity)}' has a target whose key holds another value in a join column both keys share. A shared column holds one value (ADR-0026)."
            );
        }
    }

    private List<JoinWrite> ListFor(WriteKind kind) =>
        kind switch
        {
            WriteKind.JoinDeleteByOwner => _ownerDeletes,
            WriteKind.JoinDelete => _pairDeletes,
            WriteKind.JoinInsert => _pairInserts,
            _ => throw new ArgumentOutOfRangeException(
                nameof(kind),
                kind,
                "Not a join write kind."
            ),
        };

    private readonly record struct JoinWrite(JoinOwner Owner, IJoinKeys? Keys, int Position);
}
