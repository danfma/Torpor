namespace Torpor.Sql.Syntax;

/// <summary>
/// Implemented by dialects that can render a multi-row update from parallel column arrays
/// (<see cref="UnnestUpdateStatement"/>), such as PostgreSQL's
/// <c>UPDATE ... FROM unnest(...) WITH ORDINALITY</c>.
/// </summary>
/// <remarks>
/// Kept separate from <see cref="ISqlDialect"/> so dialects without array-unnest update syntax
/// stay unchanged and continue to compile without implementing it.
/// </remarks>
public interface IUnnestUpdateDialect
{
    /// <summary>Writes a multi-row <c>UPDATE</c> driven by column array parameters.</summary>
    /// <param name="statement">The statement.</param>
    /// <param name="writer">The writer that collects the SQL text.</param>
    /// <exception cref="System.ArgumentNullException">
    /// <paramref name="statement"/> or <paramref name="writer"/> is <see langword="null"/>.
    /// </exception>
    void Write(UnnestUpdateStatement statement, SqlTextWriter writer);
}
