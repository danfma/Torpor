namespace Torpor.Sql.Schema;

/// <summary>Creates a table with its columns and primary key.</summary>
/// <param name="Table">The table.</param>
/// <param name="Sql">The statement, written by the dialect.</param>
public sealed record CreateTableDdl(TableName Table, string Sql) : DdlStatement(Sql);
