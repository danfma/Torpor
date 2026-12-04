namespace Torpor.Sql.Syntax;

/// <summary>
/// A complete SQL statement of the neutral syntax tree. The node set belongs to Torpor: its
/// constructor is internal, so third parties implement dialects (<see cref="ISqlDialect"/>), not
/// nodes.
/// </summary>
public abstract class SqlStatement
{
    internal SqlStatement() { }

    /// <summary>
    /// Writes this statement through the <see cref="ISqlDialect.Write(SelectStatement, SqlTextWriter)"/>
    /// overload for its type, on the dialect of <paramref name="writer"/>.
    /// </summary>
    /// <param name="writer">The writer that collects the text; its dialect writes the statement.</param>
    /// <exception cref="System.ArgumentNullException"><paramref name="writer"/> is null.</exception>
    public abstract void Accept(SqlTextWriter writer);
}
