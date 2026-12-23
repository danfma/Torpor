namespace Torpor.Generators.Contexts.Queries;

/// <summary>What the rows of a query are, which decides the control parameters it takes.</summary>
internal enum RowsRead
{
    /// <summary>The entity.</summary>
    Entities,

    /// <summary>What a <c>select</c> reads instead of it.</summary>
    Values,

    /// <summary>Unknown: the text was not read, so no rule of the result's shape applies.</summary>
    Unknown,
}
