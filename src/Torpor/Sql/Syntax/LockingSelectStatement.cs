using System;

namespace Torpor.Sql.Syntax;

/// <summary>
/// A <see cref="SelectStatement"/> whose returned rows are locked until the transaction ends. An
/// unlocked select is a plain <see cref="SelectStatement"/>, so there is no "no lock" here: a
/// dialect cannot drop the lock without failing to compile.
/// </summary>
public sealed class LockingSelectStatement : SqlStatement
{
    private LockingSelectStatement(SelectStatement select, SqlRowLock rowLock)
    {
        Select = select;
        RowLock = rowLock;
    }

    /// <summary>Gets the select whose rows are locked.</summary>
    public SelectStatement Select { get; }

    /// <summary>Gets the lock taken on every returned row.</summary>
    public SqlRowLock RowLock { get; }

    /// <inheritdoc />
    public override void Accept(SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);

        writer.Dialect.Write(this, writer);
    }

    /// <summary>Creates a select that locks the rows it returns.</summary>
    /// <param name="select">The select.</param>
    /// <param name="rowLock">The lock taken on every returned row.</param>
    /// <returns>The statement.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="select"/> or <paramref name="rowLock"/> is null.</exception>
    public static LockingSelectStatement Of(SelectStatement select, SqlRowLock rowLock)
    {
        ArgumentNullException.ThrowIfNull(select);
        ArgumentNullException.ThrowIfNull(rowLock);

        return new(select, rowLock);
    }
}
