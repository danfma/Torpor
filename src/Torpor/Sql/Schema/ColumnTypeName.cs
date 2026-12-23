namespace Torpor.Sql.Schema;

/// <summary>
/// The name of the type a script writes for a column, by which columns are compared. A type the
/// mapping names is quoted in the script, so it is not the dialect's type of the same spelling.
/// </summary>
/// <param name="Text">The name, as messages show it.</param>
/// <param name="IsNamed">Whether the mapping names it.</param>
internal readonly record struct ColumnTypeName(string Text, bool IsNamed);
