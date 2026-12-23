namespace Torpor.Sql;

/// <summary>
/// One DDL statement written by a dialect. Torpor runs none of them: the application's migrations
/// do. The set of statements belongs to Torpor: the constructor is internal.
/// </summary>
public abstract record DdlStatement
{
    internal DdlStatement(string sql) => Sql = sql;

    /// <summary>Gets the statement, without a final semicolon.</summary>
    public string Sql { get; }
}
