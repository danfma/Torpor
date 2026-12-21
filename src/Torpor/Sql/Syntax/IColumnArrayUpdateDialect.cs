namespace Torpor.Sql.Syntax;

/// <summary>
/// Implemented by dialects that can render a multi-row update from parallel column arrays
/// (<see cref="ColumnArrayUpdateStatement"/>), such as PostgreSQL's
/// <c>UPDATE ... FROM unnest(...) WITH ORDINALITY</c>.
/// </summary>
/// <remarks>
/// <para>
/// Kept separate from <see cref="ISqlDialect"/> so dialects without column-array update syntax stay
/// unchanged and continue to compile without implementing it.
/// </para>
/// <para>
/// A dialect that aliases the target table and the column-array row source writes those qualified
/// column identifiers through <see cref="SqlTextWriter.WriteIdentifier"/> rather than through
/// <see cref="ColumnReference.Accept"/>, because <see cref="ColumnReference"/> models an unaliased
/// column name and a decorator would otherwise see bare names without their qualifiers.
/// </para>
/// </remarks>
public interface IColumnArrayUpdateDialect
{
    /// <summary>Writes a multi-row <c>UPDATE</c> driven by column array parameters.</summary>
    /// <param name="statement">The statement.</param>
    /// <param name="writer">The writer that collects the SQL text.</param>
    /// <exception cref="System.ArgumentNullException">
    /// <paramref name="statement"/> or <paramref name="writer"/> is <see langword="null"/>.
    /// </exception>
    void Write(ColumnArrayUpdateStatement statement, SqlTextWriter writer);
}
