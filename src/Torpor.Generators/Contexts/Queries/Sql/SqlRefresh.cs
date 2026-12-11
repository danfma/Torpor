namespace Torpor.Generators.Contexts.Queries.Sql;

/// <summary>
/// What <c>[Sql(RefreshEntity = ...)]</c> asks of a tracked row: the generator's own mirror of the
/// runtime's <c>EntityRefresh</c>, whose numbers the attribute holds (the generator cannot name
/// that type). <see cref="Undefined"/> is a number the enum has no member for.
/// </summary>
internal enum SqlRefresh
{
    /// <summary>The attribute holds a number <c>EntityRefresh</c> does not define.</summary>
    Undefined = -1,

    /// <summary>The tracked instance is returned as it is.</summary>
    None = 0,

    /// <summary>Only the version is taken from the row.</summary>
    Version = 1,

    /// <summary>The whole state is taken from the row.</summary>
    Full = 2,
}
