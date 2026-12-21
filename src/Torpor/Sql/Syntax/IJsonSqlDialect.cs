namespace Torpor.Sql.Syntax;

/// <summary>
/// Implemented by dialects that can render JSON path extraction, containment, key-existence, and
/// JSON-path ordering nodes (ADR-0037).
/// </summary>
/// <remarks>
/// <para>
/// Kept separate from <see cref="ISqlDialect"/> so dialects without JSON operator syntax stay
/// unchanged and continue to compile without implementing it, matching
/// <see cref="IColumnArrayUpdateDialect"/>.
/// </para>
/// <para>
/// Implementers write every child node (<see cref="JsonPathExtract.Column"/>,
/// <see cref="JsonContains.Target"/>, <see cref="JsonContains.Probe"/>,
/// <see cref="JsonHasKey.Target"/>, <see cref="JsonHasKey.Key"/>,
/// <see cref="JsonHasAnyKey.Target"/>, each element of <see cref="JsonHasAnyKey.Keys"/>,
/// <see cref="JsonHasAllKeys.Target"/>, each element of <see cref="JsonHasAllKeys.Keys"/>,
/// <see cref="AscendingJsonOrder.Expression"/>, and <see cref="DescendingJsonOrder.Expression"/>)
/// through <c>Accept(writer)</c>, so decorating dialects see every nested node.
/// </para>
/// <para>
/// Built-in cast keywords for <see cref="JsonScalarType"/> must be written raw rather than through
/// <see cref="SqlTextWriter.WriteIdentifier"/> so providers do not quote built-in type names.
/// </para>
/// </remarks>
public interface IJsonSqlDialect
{
    /// <summary>Writes a JSON path extraction expression, with optional text cast.</summary>
    /// <param name="expression">The extraction expression.</param>
    /// <param name="writer">The writer that collects the SQL text.</param>
    /// <exception cref="System.ArgumentNullException">
    /// <paramref name="expression"/> or <paramref name="writer"/> is <see langword="null"/>.
    /// </exception>
    void Write(JsonPathExtract expression, SqlTextWriter writer);

    /// <summary>Writes a JSON containment predicate (PostgreSQL: <c>@&gt;</c>).</summary>
    /// <param name="expression">The containment predicate.</param>
    /// <param name="writer">The writer that collects the SQL text.</param>
    /// <exception cref="System.ArgumentNullException">
    /// <paramref name="expression"/> or <paramref name="writer"/> is <see langword="null"/>.
    /// </exception>
    void Write(JsonContains expression, SqlTextWriter writer);

    /// <summary>Writes a single JSON key or array-element existence predicate (PostgreSQL: <c>?</c>).</summary>
    /// <param name="expression">The existence predicate.</param>
    /// <param name="writer">The writer that collects the SQL text.</param>
    /// <exception cref="System.ArgumentNullException">
    /// <paramref name="expression"/> or <paramref name="writer"/> is <see langword="null"/>.
    /// </exception>
    void Write(JsonHasKey expression, SqlTextWriter writer);

    /// <summary>Writes an any-key or any-element JSON existence predicate (PostgreSQL: <c>?|</c>).</summary>
    /// <param name="expression">The existence predicate.</param>
    /// <param name="writer">The writer that collects the SQL text.</param>
    /// <exception cref="System.ArgumentNullException">
    /// <paramref name="expression"/> or <paramref name="writer"/> is <see langword="null"/>.
    /// </exception>
    void Write(JsonHasAnyKey expression, SqlTextWriter writer);

    /// <summary>Writes an all-keys or all-elements JSON existence predicate (PostgreSQL: <c>?&amp;</c>).</summary>
    /// <param name="expression">The existence predicate.</param>
    /// <param name="writer">The writer that collects the SQL text.</param>
    /// <exception cref="System.ArgumentNullException">
    /// <paramref name="expression"/> or <paramref name="writer"/> is <see langword="null"/>.
    /// </exception>
    void Write(JsonHasAllKeys expression, SqlTextWriter writer);

    /// <summary>Writes an ascending sort key over a JSON path extraction.</summary>
    /// <param name="order">The ascending JSON order key.</param>
    /// <param name="writer">The writer that collects the SQL text.</param>
    /// <exception cref="System.ArgumentNullException">
    /// <paramref name="order"/> or <paramref name="writer"/> is <see langword="null"/>.
    /// </exception>
    void Write(AscendingJsonOrder order, SqlTextWriter writer);

    /// <summary>Writes a descending sort key over a JSON path extraction.</summary>
    /// <param name="order">The descending JSON order key.</param>
    /// <param name="writer">The writer that collects the SQL text.</param>
    /// <exception cref="System.ArgumentNullException">
    /// <paramref name="order"/> or <paramref name="writer"/> is <see langword="null"/>.
    /// </exception>
    void Write(DescendingJsonOrder order, SqlTextWriter writer);
}
