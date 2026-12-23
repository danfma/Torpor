namespace Torpor.Sql.Schema;

/// <summary>Creates a schema that a mapping names, unless it exists.</summary>
/// <param name="Schema">The schema, unquoted.</param>
/// <param name="Sql">The statement, written by the dialect.</param>
public sealed record CreateSchemaDdl(string Schema, string Sql) : DdlStatement(Sql);
