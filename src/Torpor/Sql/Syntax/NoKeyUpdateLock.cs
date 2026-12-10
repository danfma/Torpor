using System;

namespace Torpor.Sql.Syntax;

/// <summary>
/// The row lock of an update that changes no key column (<c>FOR NO KEY UPDATE</c> in PostgreSQL):
/// it excludes every other writer and locker of the row's columns, and waits for them.
/// </summary>
/// <remarks>
/// What the node guarantees is that exclusion. That another transaction's insert of a row that
/// references the locked one does not wait is PostgreSQL's behaviour under this lock, not a
/// guarantee of the node: a dialect whose database lacks the strength writes its exclusive row
/// lock, under which those inserts wait.
/// </remarks>
public sealed class NoKeyUpdateLock : SqlRowLock
{
    private static readonly NoKeyUpdateLock Instance = new();

    private NoKeyUpdateLock() { }

    /// <inheritdoc />
    public override void Accept(SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);

        writer.Dialect.Write(this, writer);
    }

    /// <summary>Gets the lock; the node has no state, so every call returns the same instance.</summary>
    /// <returns>The one instance.</returns>
    public static NoKeyUpdateLock Create() => Instance;
}
