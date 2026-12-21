using System;
using System.Collections.Generic;
using System.Data.Common;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Writes;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Tracking;

/// <summary>
/// Dedicated <see cref="WriteSource"/> for element collection deletes and inserts (ADR-0036):
/// keeps <see cref="PendingWrite"/> and <c>PendingWriteCursor</c> untouched by indexing flat work
/// lists, checks <c>IsReadOnlyAt</c> so re-entrant <c>SetReadOnly</c> never emits writes for an
/// owner that became read-only mid-flush, and settles touched bags outside
/// <c>EntityTracker.AcceptWrites</c>'s <c>_pendingWrites &gt; 0</c> guard.
/// </summary>
internal sealed class ElementCollectionWriteSource(IElementWriteHost host)
    : WriteSource,
        IElementWriteRecorder
{
    private readonly List<ElementWriteItem> _deletes = [];
    private readonly List<ElementWriteItem> _inserts = [];
    private readonly List<PendingBag> _pendingBags = [];

    public void Reset()
    {
        _deletes.Clear();
        _inserts.Clear();
        _pendingBags.Clear();
    }

    public void RecordDelete(int entryIndex, int edgeIndex) =>
        _deletes.Add(new ElementWriteItem(entryIndex, edgeIndex, -1, OwnerIsAdded: false));

    public void RecordMembership(
        int entryIndex,
        int edgeIndex,
        IElementCollectionBag bag,
        bool ownerIsAdded
    )
    {
        if (!ownerIsAdded && bag.StoredRows != StoredRowsState.Empty)
        {
            _deletes.Add(new ElementWriteItem(entryIndex, edgeIndex, -1, OwnerIsAdded: false));
        }

        var count = bag.LoadedCount;

        for (var elementIndex = 0; elementIndex < count; elementIndex++)
        {
            _inserts.Add(new ElementWriteItem(entryIndex, edgeIndex, elementIndex, ownerIsAdded));
        }

        _pendingBags.Add(new PendingBag(entryIndex, bag, ownerIsAdded));
    }

    public bool IsWriting(int entryIndex)
    {
        for (var index = 0; index < _deletes.Count; index++)
        {
            if (_deletes[index].EntryIndex == entryIndex)
            {
                return true;
            }
        }

        for (var index = 0; index < _inserts.Count; index++)
        {
            if (_inserts[index].EntryIndex == entryIndex)
            {
                return true;
            }
        }

        return false;
    }

    public PendingWrite NextWrite(WriteKind kind, int start)
    {
        var list = ListFor(kind);

        for (var index = start; index < list.Count; index++)
        {
            var item = list[index];

            if (!ShouldEmit(kind, in item))
            {
                continue;
            }

            if (!item.OwnerIsAdded)
            {
                host.ThrowIfIdentifierAltered(item.EntryIndex);
            }

            return new PendingWrite(this, index, kind, default);
        }

        return default;
    }

    public bool HasWrite(WriteKind kind, int start)
    {
        var list = ListFor(kind);

        for (var index = start; index < list.Count; index++)
        {
            var item = list[index];

            if (ShouldEmit(kind, in item))
            {
                return true;
            }
        }

        return false;
    }

    public override string PrepareWrite(
        in PendingWrite write,
        DbParameterCollection parameters,
        IParameterBinder binder
    )
    {
        var item = ListFor(write.Kind)[write.Index];

        host.EnsureOwnership(item.EntryIndex);

        var sink = new ParameterSink(parameters, binder);
        var owner = host.EntityAt(item.EntryIndex);

        host.OwnerKey.BindForInsert(owner, sink);
        host.BindTenant(sink);

        if (write.Kind == WriteKind.ElementDelete)
        {
            return host.Statements.ElementDeletes[item.EdgeIndex];
        }

        host.Associations.ElementCollections[item.EdgeIndex]
            .BindElementAt(owner, item.ElementIndex, sink);

        return host.Statements.ElementInserts[item.EdgeIndex];
    }

    public override void VerifyAffected(in PendingWrite write, int affected)
    {
        if (write.Kind == WriteKind.ElementDelete)
        {
            return;
        }

        var item = _inserts[write.Index];
        var edge = host.Associations.ElementCollections[item.EdgeIndex];

        if (affected < 0)
        {
            throw new InvalidOperationException(
                $"The database provider did not report the rows affected by the element insert of '{edge.OwnerType}.{edge.Collection}', so the write cannot be checked."
            );
        }

        if (affected == 0)
        {
            var id = host.OwnerKey.Identify(host.EntityAt(item.EntryIndex));

            throw new StaleObjectStateException(edge.OwnerType, id);
        }

        if (affected != 1)
        {
            throw new InvalidOperationException(
                $"The element insert of '{edge.OwnerType}.{edge.Collection}' affected {affected} rows instead of 1."
            );
        }
    }

    public override bool ReturnsVersion(WriteKind kind) => false;

    public override void VerifyReturnedVersion(
        in PendingWrite write,
        int affected,
        bool returned,
        uint version
    ) =>
        throw new InvalidOperationException(
            "Element collection writes never return a generated version."
        );

    public void AcceptWrites()
    {
        for (var index = 0; index < _pendingBags.Count; index++)
        {
            var pending = _pendingBags[index];

            if (pending.OwnerIsAdded || !host.IsReadOnlyAt(pending.EntryIndex))
            {
                pending.Bag.Accept(ownerRemoved: false);
            }
        }

        Reset();
    }

    public void RejectWrites() => Reset();

    private List<ElementWriteItem> ListFor(WriteKind kind) =>
        kind switch
        {
            WriteKind.ElementDelete => _deletes,
            WriteKind.ElementInsert => _inserts,
            _ => throw new ArgumentOutOfRangeException(
                nameof(kind),
                kind,
                "Not an element collection write kind."
            ),
        };

    private bool ShouldEmit(WriteKind kind, in ElementWriteItem item) =>
        kind == WriteKind.ElementDelete
            ? host.IsRemovedAt(item.EntryIndex) || !host.IsReadOnlyAt(item.EntryIndex)
            : item.OwnerIsAdded
                || (!host.IsRemovedAt(item.EntryIndex) && !host.IsReadOnlyAt(item.EntryIndex));

    private readonly record struct ElementWriteItem(
        int EntryIndex,
        int EdgeIndex,
        int ElementIndex,
        bool OwnerIsAdded
    );

    private readonly record struct PendingBag(
        int EntryIndex,
        IElementCollectionBag Bag,
        bool OwnerIsAdded
    );
}
