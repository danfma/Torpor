namespace Torpor.Sql.Schema;

/// <summary>Creates an index.</summary>
/// <param name="Table">The indexed table.</param>
/// <param name="IndexName">The index name, unquoted.</param>
/// <param name="Sql">The statement, written by the dialect.</param>
public sealed record CreateIndexDdl(TableName Table, string IndexName, string Sql)
    : DdlStatement(Sql);
