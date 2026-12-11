namespace Torpor.Sql.Schema;

/// <summary>One difference between the mappings and the database (ADR-0029).</summary>
public sealed class SchemaMismatch
{
    internal SchemaMismatch(
        SchemaMismatchKind kind,
        TableName table,
        string? column,
        string entity,
        string message
    )
    {
        Kind = kind;
        Table = table;
        Column = column;
        Entity = entity;
        Message = message;
    }

    /// <summary>Gets what was found.</summary>
    public SchemaMismatchKind Kind { get; }

    /// <summary>Gets the table, as the mapping names it.</summary>
    public TableName Table { get; }

    /// <summary>Gets the column, or <see langword="null"/> for a mismatch of the table or of a type.</summary>
    public string? Column { get; }

    /// <summary>Gets the entity whose mapping the mismatch was found for.</summary>
    public string Entity { get; }

    /// <summary>Gets the description: what the mapping expects and what the database has.</summary>
    public string Message { get; }

    /// <summary>Returns <see cref="Message"/>.</summary>
    /// <returns>The description.</returns>
    public override string ToString() => Message;
}
