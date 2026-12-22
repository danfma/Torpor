namespace Torpor.Sql.Syntax;

/// <summary>
/// A closed structural clause of a statement (such as a table alias binding or join clause), laid
/// out by its containing statement. The node set belongs to Torpor: its constructor is internal, so
/// third parties implement dialects (<see cref="ISqlDialect"/>), not nodes.
/// </summary>
public abstract class SqlClause
{
    internal SqlClause() { }

    /// <summary>
    /// Writes this clause through the <c>Write</c> overload of its type on the
    /// <see cref="ISqlDialect"/> of <paramref name="writer"/>.
    /// </summary>
    /// <param name="writer">The writer that collects the text; its dialect writes the clause.</param>
    /// <exception cref="System.ArgumentNullException"><paramref name="writer"/> is null.</exception>
    public abstract void Accept(SqlTextWriter writer);
}
