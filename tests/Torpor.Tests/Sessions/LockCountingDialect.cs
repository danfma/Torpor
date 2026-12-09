using Torpor.Sql.Syntax;
using Torpor.Tests.Sql.Syntax;

namespace Torpor.Tests.Sessions;

/// <summary>PostgreSQL, counting the locking selects it is asked to write.</summary>
internal sealed class LockCountingDialect : DelegatingDialect
{
    /// <summary>Gets how many locking selects were written.</summary>
    public int LockingSelects { get; private set; }

    public override void Write(LockingSelectStatement statement, SqlTextWriter writer)
    {
        LockingSelects++;
        base.Write(statement, writer);
    }
}
