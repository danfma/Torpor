using System.Collections.Generic;
using Torpor.Sessions.Writes;

namespace Torpor.Sessions.Joins.Coalescing;

/// <summary>The inserts of many links of one join table. Like a single insert, it is not checked.</summary>
internal sealed class JoinArrayInsert(
    List<JoinWrite> writes,
    int[] members,
    JoinStatements statements
) : JoinArrayCommand(writes, members, statements)
{
    public override bool ReturnsVersion(WriteKind kind) => false;

    public override void VerifyAffected(in PendingWrite write, int affected) { }

    private protected override string TextFor(WriteKind kind) => Sql.Insert;
}
