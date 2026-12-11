namespace Torpor.Sql.Enums;

/// <summary>The check constraint that keeps an enum column to its accepted values.</summary>
/// <param name="Table">The table it changes.</param>
/// <param name="ConstraintName">The constraint name, unquoted.</param>
/// <param name="Sql">The statement, written by the dialect.</param>
public sealed record AddEnumConstraintDdl(TableName Table, string ConstraintName, string Sql)
    : EnumDdlStatement(Sql);
