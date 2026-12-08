namespace Torpor.Generators.Contexts;

/// <summary>
/// A parameter of a query method. <see cref="Type"/> is its type as generated code names it,
/// compared with a column's value type; <see cref="TypeDisplay"/> is how messages name it.
/// </summary>
internal sealed record QueryParameter(
    string Name,
    string Type,
    string TypeDisplay,
    bool IsCancellationToken,
    bool IsByReference,
    bool IsNullable,
    SourceAnchor Span
);
