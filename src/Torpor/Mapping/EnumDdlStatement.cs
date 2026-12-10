using Torpor.Sql;

namespace Torpor.Mapping;

/// <summary>
/// One DDL statement that keeps an enum column to the values its mapping accepts (ADR-0021,
/// Decision 9). Torpor runs none of them: the application's migrations do.
/// </summary>
/// <param name="Kind">What the statement does.</param>
/// <param name="Table">The table it changes; null for a type.</param>
/// <param name="Name">The constraint name, or the type name as the mapping gave it; unquoted.</param>
/// <param name="Sql">The statement, with identifiers quoted by the dialect.</param>
public sealed record EnumDdlStatement(EnumDdlKind Kind, TableName? Table, string Name, string Sql);
