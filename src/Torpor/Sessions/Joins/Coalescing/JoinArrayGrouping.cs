using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Torpor.Sessions.Writes;

namespace Torpor.Sessions.Joins.Coalescing;

/// <summary>
/// Decides which join writes of a flush go together: those of one join table and kind, when there
/// are at least the threshold of them. It keeps which command writes each grouped link; the writes
/// themselves do not change, so a flush below the threshold pays nothing for it.
/// </summary>
internal sealed class JoinArrayGrouping
{
    private readonly List<JoinArrayCommand> _commands = [];
    private readonly List<string> _seen = [];

    // By the position of the write; empty for a kind with no group.
    private readonly List<JoinArrayCommand?> _ofDelete = [];
    private readonly List<JoinArrayCommand?> _ofInsert = [];

    /// <summary>Gets whether a delete was grouped, whose rows only a transaction can take back.</summary>
    public bool Deletes { get; private set; }

    /// <summary>Gets whether any write was grouped.</summary>
    public bool HasCommands => _commands.Count > 0;

    /// <summary>Gets the command that writes a link with others, if one does.</summary>
    public JoinArrayCommand? CommandAt(WriteKind kind, int index)
    {
        var commands =
            kind == WriteKind.JoinDelete ? _ofDelete
            : kind == WriteKind.JoinInsert ? _ofInsert
            : null;

        return commands is not null && index < commands.Count ? commands[index] : null;
    }

    /// <summary>Gives the writes of each large enough group one command.</summary>
    public void Group(List<JoinWrite> deletes, List<JoinWrite> inserts)
    {
        Group(deletes, _ofDelete, delete: true, JoinArrayThresholds.Delete);
        Group(inserts, _ofInsert, delete: false, JoinArrayThresholds.Insert);
    }

    /// <summary>Gives the rented arrays back and forgets the commands.</summary>
    public void Release()
    {
        foreach (var command in _commands)
        {
            command.Release();
        }

        _commands.Clear();
        _ofDelete.Clear();
        _ofInsert.Clear();
        Deletes = false;
    }

    private void Group(
        List<JoinWrite> writes,
        List<JoinArrayCommand?> commands,
        bool delete,
        int threshold
    )
    {
        if (writes.Count < threshold)
        {
            return;
        }

        _seen.Clear();

        for (var first = 0; first < writes.Count; first++)
        {
            var statements = StatementsOf(writes[first]);

            if (statements.Arrays is not { } arrays || _seen.Contains(arrays.Delete))
            {
                continue;
            }

            // The text names the table and its columns, so it stands for the join table, also
            // across the types of a hierarchy, which each render their own.
            _seen.Add(arrays.Delete);

            var count = CountOf(writes, first, arrays);

            if (count < threshold)
            {
                continue;
            }

            var members = MembersOf(writes, first, arrays, count);

            var command = delete
                ? (JoinArrayCommand)new JoinArrayDelete(writes, members, statements)
                : new JoinArrayInsert(writes, members, statements);

            _commands.Add(command);
            Deletes |= delete;

            if (commands.Count == 0)
            {
                CollectionsMarshal.SetCount(commands, writes.Count);
                CollectionsMarshal.AsSpan(commands).Clear();
            }

            foreach (var member in members)
            {
                commands[member] = command;
            }
        }
    }

    private static int CountOf(List<JoinWrite> writes, int first, JoinArraySql arrays)
    {
        var count = 0;

        for (var index = first; index < writes.Count; index++)
        {
            if (IsOfTable(writes[index], arrays))
            {
                count++;
            }
        }

        return count;
    }

    private static int[] MembersOf(
        List<JoinWrite> writes,
        int first,
        JoinArraySql arrays,
        int count
    )
    {
        var members = new int[count];
        var next = 0;

        for (var index = first; next < count; index++)
        {
            if (IsOfTable(writes[index], arrays))
            {
                members[next++] = index;
            }
        }

        return members;
    }

    private static bool IsOfTable(in JoinWrite write, JoinArraySql arrays) =>
        StatementsOf(write).Arrays is { } other
        && string.Equals(other.Delete, arrays.Delete, StringComparison.Ordinal);

    private static JoinStatements StatementsOf(in JoinWrite write) =>
        write.Owner.Host.Statements.Joins[write.Owner.JoinIndex];
}
