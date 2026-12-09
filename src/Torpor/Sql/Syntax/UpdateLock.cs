using System;

namespace Torpor.Sql.Syntax;

/// <summary>
/// The exclusive row lock that waits (<c>FOR UPDATE</c> in PostgreSQL): no other transaction
/// updates, deletes or locks the row until this one ends.
/// </summary>
public sealed class UpdateLock : SqlRowLock
{
    private static readonly UpdateLock Instance = new();

    private UpdateLock() { }

    /// <inheritdoc />
    public override void Accept(SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);

        writer.Dialect.Write(this, writer);
    }

    /// <summary>Gets the lock; the node has no state, so every call returns the same instance.</summary>
    /// <returns>The one instance.</returns>
    public static UpdateLock Create() => Instance;
}
