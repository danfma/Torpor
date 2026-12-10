namespace Torpor.Sql.Syntax;

/// <summary>
/// A closed row lock of a <see cref="LockingSelectStatement"/>, laid out by its containing
/// statement: one sealed node per clause, so a dialect writes each lock in its own <c>Write</c>
/// overload and never switches over one.
/// </summary>
/// <remarks>
/// A node names a strength, and what it guarantees is what it excludes. A dialect never writes a
/// weaker lock than the node asks, and never none: a database that lacks a strength gets the next
/// stronger lock it has.
/// </remarks>
public abstract class SqlRowLock
{
    internal SqlRowLock() { }

    /// <summary>Dispatches this lock to the writer's dialect.</summary>
    /// <param name="writer">The writer that collects the text; its dialect writes the lock.</param>
    /// <exception cref="System.ArgumentNullException"><paramref name="writer"/> is null.</exception>
    public abstract void Accept(SqlTextWriter writer);
}
