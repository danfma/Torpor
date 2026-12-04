namespace Torpor.Sql.Syntax;

/// <summary>
/// An expression of the neutral syntax tree. The node set belongs to Torpor: its constructor is
/// internal, so third parties implement dialects (<see cref="ISqlDialect"/>), not nodes. A new
/// operator is always a new node, never a field of an existing one.
/// </summary>
public abstract class SqlExpression
{
    internal SqlExpression() { }

    /// <summary>
    /// Writes this expression through the <see cref="ISqlDialect.Write(SelectStatement, SqlTextWriter)"/>
    /// overload for its type, on the dialect of <paramref name="writer"/>.
    /// </summary>
    /// <param name="writer">The writer that collects the text; its dialect writes the expression.</param>
    /// <exception cref="System.ArgumentNullException"><paramref name="writer"/> is null.</exception>
    public abstract void Accept(SqlTextWriter writer);
}
