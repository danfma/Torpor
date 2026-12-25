using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Torpor.Sessions.Writes;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions.Joins.Coalescing;

/// <summary>
/// Decides which join writes of a flush go together: those of one join table and kind, when there
/// are at least the threshold of them. It keeps which command writes each grouped link; the writes
/// themselves do not change, so a flush below the threshold pays nothing for it.
/// </summary>
internal sealed class JoinArrayGrouping
{
    private readonly List<JoinArrayCommand> _commands = [];
    private readonly List<JoinArraySql> _seen = [];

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
    /// <param name="reused">The grouping of an earlier flush, released, if there was one.</param>
    /// <param name="deletes">The deletes of links of the flush.</param>
    /// <param name="inserts">The inserts of links of the flush.</param>
    /// <param name="atLeast">The fewest links a group may have, above its threshold.</param>
    /// <returns>
    /// The grouping; <paramref name="reused"/>, with no command, when no join table has enough
    /// links, so such a flush makes nothing.
    /// </returns>
    public static JoinArrayGrouping? Of(
        JoinArrayGrouping? reused,
        List<JoinWrite> deletes,
        List<JoinWrite> inserts,
        int atLeast
    )
    {
        var fewestDeletes = Math.Max(JoinArrayThresholds.Delete, atLeast);
        var fewestInserts = Math.Max(JoinArrayThresholds.Insert, atLeast);

        if (!HasGroup(deletes, fewestDeletes) && !HasGroup(inserts, fewestInserts))
        {
            return reused;
        }

        var grouping = reused ?? new JoinArrayGrouping();

        grouping.Group(deletes, grouping._ofDelete, delete: true, fewestDeletes);
        grouping.Group(inserts, grouping._ofInsert, delete: false, fewestInserts);

        return grouping;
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

            if (statements.Arrays is not { } arrays || IsSeen(arrays))
            {
                continue;
            }

            // A join table has one owning collection (TORP0176) and a hierarchy one set of
            // statements, so the statements stand for the join table.
            _seen.Add(arrays);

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

    // By reference, as IsOfTable: JoinArraySql is a record, whose Equals compares the values.
    private bool IsSeen(JoinArraySql arrays)
    {
        foreach (var seen in _seen)
        {
            if (ReferenceEquals(seen, arrays))
            {
                return true;
            }
        }

        return false;
    }

    // Allocates nothing: a flush with many writes and no large enough group must cost what it did.
    private static bool HasGroup(List<JoinWrite> writes, int threshold)
    {
        for (var first = 0; first <= writes.Count - threshold; first++)
        {
            if (
                StatementsOf(writes[first]).Arrays is { } arrays
                && CountOf(writes, first, arrays) >= threshold
            )
            {
                return true;
            }
        }

        return false;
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
        ReferenceEquals(StatementsOf(write).Arrays, arrays);

    private static JoinStatements StatementsOf(in JoinWrite write) =>
        write.Owner.Host.Statements.Joins[write.Owner.JoinIndex];
}
