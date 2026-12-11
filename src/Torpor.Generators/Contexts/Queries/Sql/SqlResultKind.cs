namespace Torpor.Generators.Contexts.Queries.Sql;

/// <summary>What the rows of a <c>[Sql]</c> query are read as, decided in this order: a mapped entity, a scalar, a class to project into (ADR-0023, Decision 4).</summary>
internal enum SqlResultKind
{
    /// <summary>No result: the statement runs and its count is discarded.</summary>
    None,

    /// <summary>Tracked entities, through <c>AddEntity</c>.</summary>
    Entity,

    /// <summary>One value per row: a type of the core's own set, or one a mapping stores in a column.</summary>
    Scalar,

    /// <summary>A new object per row, through a projection the generator wrote.</summary>
    Dto,
}
