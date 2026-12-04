namespace Torpor.Sql.Syntax;

/// <summary>
/// A complete SQL statement of the neutral syntax tree. The node set belongs to Torpor: its
/// constructor is internal, so third parties implement dialects (<see cref="ISqlDialect"/>), not
/// nodes.
/// </summary>
public abstract class SqlStatement
{
    internal SqlStatement() { }

    /// <summary>Writes this statement through the <paramref name="dialect"/> overload for its type.</summary>
    /// <param name="dialect">The dialect that writes the statement.</param>
    /// <param name="writer">The writer that collects the text.</param>
    public abstract void Accept(ISqlDialect dialect, SqlTextWriter writer);
}
