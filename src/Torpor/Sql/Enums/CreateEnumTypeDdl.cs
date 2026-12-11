namespace Torpor.Sql.Enums;

/// <summary>The creation of a native enum type; it comes before every statement that uses it.</summary>
/// <param name="Type">The type, as the mapping spelled it.</param>
/// <param name="Sql">The statement, written by the dialect.</param>
public sealed record CreateEnumTypeDdl(DatabaseTypeName Type, string Sql) : EnumDdlStatement(Sql);
