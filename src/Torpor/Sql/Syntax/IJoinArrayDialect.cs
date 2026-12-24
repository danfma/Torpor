namespace Torpor.Sql.Syntax;

/// <summary>
/// A dialect that writes many join rows with one statement, from one array parameter per column
/// (ADR-0035, Slice 5). Only PostgreSQL does; a dialect without it keeps one command per row.
/// </summary>
internal interface IJoinArrayDialect
{
    /// <summary>Writes the insert of the links held by the arrays.</summary>
    void WriteArrayInsert(JoinArrayShape shape, SqlTextWriter writer);

    /// <summary>
    /// Writes the delete of the links held by the arrays, which returns the position, from one, of
    /// each link it removed.
    /// </summary>
    void WriteArrayDelete(JoinArrayShape shape, SqlTextWriter writer);
}
