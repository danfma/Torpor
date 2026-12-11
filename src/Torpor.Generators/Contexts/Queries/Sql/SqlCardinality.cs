namespace Torpor.Generators.Contexts.Queries.Sql;

/// <summary>How many rows a <c>[Sql]</c> query's return type takes.</summary>
internal enum SqlCardinality
{
    /// <summary>Every row.</summary>
    List,

    /// <summary>Zero or one row; no row gives null.</summary>
    Optional,

    /// <summary>Exactly one row; no row, or a NULL, throws <c>InvalidOperationException</c>.</summary>
    Single,
}
