namespace Torpor.Sql.Syntax;

/// <summary>
/// An expression of the neutral syntax tree. The node set belongs to Torpor: its constructor is
/// internal, so third parties implement dialects (<see cref="ISqlDialect"/>), not nodes. A new
/// operator is always a new node, never a field of an existing one.
/// </summary>
public abstract class SqlExpression
{
    internal SqlExpression() { }

    /// <summary>Writes this expression through the <paramref name="dialect"/> overload for its type.</summary>
    /// <param name="dialect">The dialect that writes the expression.</param>
    /// <param name="writer">The writer that collects the text.</param>
    public abstract void Accept(ISqlDialect dialect, SqlTextWriter writer);
}
