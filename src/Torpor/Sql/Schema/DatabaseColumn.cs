namespace Torpor.Sql.Schema;

/// <summary>One column of a relation, as a database's catalog has it (ADR-0029).</summary>
/// <param name="Table">The relation, always qualified by its schema.</param>
/// <param name="Name">The column name, exact.</param>
/// <param name="Type">The column's type, qualified by its schema; a domain's base type for a column of a domain.</param>
/// <param name="ElementType">The element type of an array type, qualified; <see langword="null"/> for any other type.</param>
/// <param name="TypeDisplay">The type as the database writes it, such as <c>character varying(20)</c>, for messages.</param>
/// <param name="IsNullable">
/// Whether the column accepts NULL; <see langword="null"/> when the catalog cannot say (the
/// column of a view), so nullability is not compared.
/// </param>
/// <param name="RequiresValue">
/// Whether every <c>INSERT</c> must give the column a value: it is <c>NOT NULL</c>, has no default,
/// is not an identity or generated column, and is not a system column.
/// </param>
public sealed record DatabaseColumn(
    TableName Table,
    string Name,
    DatabaseTypeName Type,
    DatabaseTypeName? ElementType,
    string TypeDisplay,
    bool? IsNullable,
    bool RequiresValue
);
