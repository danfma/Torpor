namespace Torpor.Sql.Schema;

/// <summary>Adds a foreign key, after every table exists.</summary>
/// <param name="Table">The referencing table.</param>
/// <param name="ConstraintName">The constraint name, unquoted.</param>
/// <param name="Target">The referenced table.</param>
/// <param name="Sql">The statement, written by the dialect.</param>
public sealed record AddForeignKeyDdl(
    TableName Table,
    string ConstraintName,
    TableName Target,
    string Sql
) : DdlStatement(Sql);
