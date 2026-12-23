namespace Torpor.Sql.Schema;

/// <summary>The primary key of an expected table (ADR-0040, Decision 4).</summary>
/// <param name="Name">The constraint name, unquoted.</param>
/// <param name="Columns">The columns, in key order.</param>
internal sealed record ExpectedPrimaryKey(string Name, KeyColumns Columns);

/// <summary>A foreign key of an expected table (ADR-0040, Decision 4).</summary>
/// <param name="Name">The constraint name, unquoted.</param>
/// <param name="Columns">The referencing columns, in order.</param>
/// <param name="Target">The referenced table.</param>
/// <param name="TargetColumns">The referenced columns, paired with <paramref name="Columns"/> by position.</param>
internal sealed record ExpectedForeignKey(
    string Name,
    KeyColumns Columns,
    TableName Target,
    KeyColumns TargetColumns
);

/// <summary>An index of an expected table (ADR-0040, Decision 4).</summary>
/// <param name="Name">The index name, unquoted.</param>
/// <param name="Columns">The indexed columns, in order.</param>
internal sealed record ExpectedIndex(string Name, KeyColumns Columns);

/// <summary>The primary key an entity declares for its table.</summary>
internal sealed record DeclaredKey(string Entity, KeyColumns Columns);

/// <summary>
/// A key-owning collection of a tenant-owned owner over a global child, whose table has no tenant
/// column to reference the owner with.
/// </summary>
internal sealed record UnreferenceableOwner(string Collection, string Owner, string Child);
