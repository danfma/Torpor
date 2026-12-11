namespace Torpor.Sql.Enums;

/// <summary>
/// One DDL statement that keeps an enum column to the values its mapping accepts (ADR-0021,
/// Decision 9). Torpor runs none of them: the application's migrations do. The set of statements
/// belongs to Torpor: the constructor is internal.
/// </summary>
public abstract record EnumDdlStatement
{
    internal EnumDdlStatement(string sql) => Sql = sql;

    /// <summary>Gets the statement, written by the dialect.</summary>
    public string Sql { get; }
}
