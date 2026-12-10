using System;

namespace Torpor.Sql.Syntax;

/// <summary>
/// The exclusive row lock that fails at once instead of waiting (<c>FOR UPDATE NOWAIT</c> in
/// PostgreSQL) when another transaction holds a conflicting lock on a row.
/// </summary>
public sealed class UpdateLockNoWait : SqlRowLock
{
    private static readonly UpdateLockNoWait Instance = new();

    private UpdateLockNoWait() { }

    /// <inheritdoc />
    public override void Accept(SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);

        writer.Dialect.Write(this, writer);
    }

    /// <summary>Gets the lock; the node has no state, so every call returns the same instance.</summary>
    /// <returns>The one instance.</returns>
    public static UpdateLockNoWait Create() => Instance;
}
