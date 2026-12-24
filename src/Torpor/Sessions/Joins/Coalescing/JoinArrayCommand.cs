using System;
using System.Collections.Generic;
using System.Data.Common;
using Torpor.Sessions.Writes;
using Torpor.Sql.Binding;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions.Joins.Coalescing;

/// <summary>
/// The links of one join table and kind that a flush writes with one command, which takes the place
/// of the first of them among the writes. It is the source of that write.
/// </summary>
/// <param name="writes">The writes of the flush of this kind.</param>
/// <param name="members">The positions in <paramref name="writes"/> of the links, in write order.</param>
/// <param name="statements">The statements of the join table.</param>
internal abstract class JoinArrayCommand(
    List<JoinWrite> writes,
    int[] members,
    JoinStatements statements
) : WriteSource
{
    private KeyColumnCollector? _collector;

    /// <summary>Gets the position of the link whose place the command takes.</summary>
    public int First => members[0];

    /// <summary>Gets how many links the command writes.</summary>
    protected int Count => members.Length;

    /// <summary>Gets the statements that write many links.</summary>
    protected JoinArraySql Sql => statements.Arrays!;

    public override string PrepareWrite(
        in PendingWrite write,
        DbParameterCollection parameters,
        IParameterBinder binder
    )
    {
        _collector?.Release();

        var collector = new KeyColumnCollector(Sql.Columns, members.Length, binder.Placeholders);

        _collector = collector;

        foreach (var member in members)
        {
            var item = writes[member];
            var owner = item.Owner;

            if (!owner.IsAdded)
            {
                owner.Host.ThrowIfIdentifierAltered(owner.EntryIndex);
            }

            owner.Host.EnsureOwnership(owner.EntryIndex);
            collector.BeginRow();

            LinkPairBinding.Bind(
                in item,
                write.Kind,
                owner.Host.EntityAt(owner.EntryIndex),
                statements,
                parameters,
                collector
            );
        }

        // Arrays were checked to be bindable when the command was made.
        collector.BindColumns(parameters, (IColumnArrayBinder)binder);
        writes[First].Owner.Host.BindTenant(new ParameterSink(parameters, binder));

        return TextFor(write.Kind);
    }

    /// <summary>Gives the rented arrays back, once the flush is settled.</summary>
    public virtual void Release()
    {
        _collector?.Release();
        _collector = null;
    }

    public override bool ReturnsVersion(WriteKind kind) => false;

    public override void VerifyReturnedVersion(
        in PendingWrite write,
        int affected,
        bool returned,
        uint version
    ) => throw new InvalidOperationException("A join write never returns a generated version.");

    /// <summary>Gets the owner of a link by its position in the command.</summary>
    protected JoinOwner OwnerAt(int row) => writes[members[row]].Owner;

    private protected abstract string TextFor(WriteKind kind);
}
