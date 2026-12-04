namespace Torpor.Sql.Syntax;

/// <summary>
/// Writes the nodes of the neutral syntax tree as the text of one database: quoting, keywords and
/// statement layout. A dialect is pure text, stateless, and knows nothing about drivers; Torpor
/// caches what it renders.
/// </summary>
/// <remarks>
/// <para>
/// Each node's <c>Accept</c> calls the <c>Write</c> overload for its own type, and a dialect writes
/// a child node by calling the child's <c>Accept</c>. There is one overload per node and no default
/// implementation, so a node added to Torpor is a compile error in every dialect until it handles
/// it, never a failure at run time.
/// </para>
/// <para>
/// A dialect writes identifiers with <see cref="SqlTextWriter.WriteIdentifier"/>, which calls
/// <see cref="QuoteIdentifier"/>, and parameters with <see cref="SqlTextWriter.WriteParameter"/>,
/// which uses the driver's placeholder style.
/// </para>
/// </remarks>
public interface ISqlDialect
{
    /// <summary>Quotes an identifier, escaping any embedded quote character.</summary>
    /// <param name="identifier">The unquoted identifier.</param>
    /// <returns>The quoted identifier.</returns>
    string QuoteIdentifier(string identifier);

    /// <summary>Writes a <c>SELECT</c>.</summary>
    /// <param name="statement">The statement.</param>
    /// <param name="writer">The writer that collects the text.</param>
    void Write(SelectStatement statement, SqlTextWriter writer);

    /// <summary>Writes an <c>INSERT</c>.</summary>
    /// <param name="statement">The statement.</param>
    /// <param name="writer">The writer that collects the text.</param>
    void Write(InsertStatement statement, SqlTextWriter writer);

    /// <summary>Writes an <c>UPDATE</c>, including its assignments.</summary>
    /// <param name="statement">The statement.</param>
    /// <param name="writer">The writer that collects the text.</param>
    void Write(UpdateStatement statement, SqlTextWriter writer);

    /// <summary>Writes a column reference.</summary>
    /// <param name="expression">The expression.</param>
    /// <param name="writer">The writer that collects the text.</param>
    void Write(ColumnReference expression, SqlTextWriter writer);

    /// <summary>Writes a parameter placeholder.</summary>
    /// <param name="expression">The expression.</param>
    /// <param name="writer">The writer that collects the text.</param>
    void Write(ParameterReference expression, SqlTextWriter writer);

    /// <summary>Writes an equality.</summary>
    /// <param name="expression">The expression.</param>
    /// <param name="writer">The writer that collects the text.</param>
    void Write(Equality expression, SqlTextWriter writer);

    /// <summary>Writes a conjunction.</summary>
    /// <param name="expression">The expression.</param>
    /// <param name="writer">The writer that collects the text.</param>
    void Write(Conjunction expression, SqlTextWriter writer);
}
