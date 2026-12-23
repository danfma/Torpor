using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts;

/// <summary>
/// What a query method returns: its shape, the type it returns rows of when the shape has one (its
/// CLR identity, simple name and name in generated code, without nullability), how messages name
/// the whole type, and where it is written. <see cref="ListIsNullable"/> and
/// <see cref="RowIsNullable"/> say how the declaration annotates a list and its rows (a nullable
/// value type is a nullable row); <see cref="RowIsProvider"/> says the row is one of the core's
/// provider types, which a native query reads as a single value; <see cref="RowIsValueType"/>
/// says it is a value type, which a native query asks for as its nullable form.
/// </summary>
internal sealed record QueryReturn(
    ReturnShape Shape,
    string? RowIdentity,
    string? RowName,
    string Display,
    SourceAnchor Type,
    string? RowType = null,
    bool ListIsNullable = false,
    bool RowIsNullable = false,
    bool RowIsProvider = false,
    bool RowIsValueType = false
)
{
    /// <summary>
    /// The shape a query of entities understands: a list that is nullable, or whose rows are, is
    /// another type than the one the session returns, so it is no list of entities.
    /// </summary>
    public ReturnShape EntityShape =>
        Shape == ReturnShape.List && (ListIsNullable || RowIsNullable)
            ? ReturnShape.Unsupported
            : Shape;

    /// <summary>
    /// The shape after a <c>select</c>, where <c>long</c> and <c>bool</c> are one value and neither
    /// a count nor an exists test.
    /// </summary>
    public ReturnShape SelectedShape =>
        Shape is ReturnShape.Count or ReturnShape.Exists ? ReturnShape.Single : Shape;

    /// <summary>Whether the return type is rows of one type (a list, zero or one, or exactly one).</summary>
    public bool IsRows =>
        Shape
            is ReturnShape.List
                or ReturnShape.Optional
                or ReturnShape.Single
                or ReturnShape.Oblivious;
}
