using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts;

/// <summary>
/// What a query method returns: its shape, the type it returns rows of when the shape has one (its
/// CLR identity and simple name), how messages name the whole type, and where it is written.
/// </summary>
internal sealed record QueryReturn(
    ReturnShape Shape,
    string? RowIdentity,
    string? RowName,
    string Display,
    SourceAnchor Type
);
