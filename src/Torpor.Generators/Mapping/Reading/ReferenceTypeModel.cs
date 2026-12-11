using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Mapping.Reading;

/// <summary>
/// What an infrastructure assembly declares as its reference type (ADR-0022, Decision 2): nothing, a
/// type that does not have the shape (with the first failing rule), or a usable shape. Value-equal and
/// free of symbols, so the pipeline caches it and an edit of the attribute alone re-runs the mappings
/// that use it.
/// </summary>
/// <param name="IsDeclared">Whether the assembly carries <c>[assembly: ReferenceType(...)]</c>.</param>
/// <param name="Display">The type as it is shown in messages; empty when nothing is declared.</param>
/// <param name="Problem">The first failing rule of the shape and what was found, or <see langword="null"/>.</param>
/// <param name="Shape">The checked shape; <see langword="null"/> when nothing is declared or the type is refused.</param>
/// <param name="Declaration">Where the attribute is applied, for the diagnostics about the type itself.</param>
internal sealed record ReferenceTypeModel(
    bool IsDeclared,
    string Display,
    string? Problem,
    ReferenceTypeShapeModel? Shape,
    SourceSpan? Declaration
)
{
    /// <summary>The model of an assembly that names no reference type.</summary>
    public static ReferenceTypeModel None { get; } = new(false, "", null, null, null);
}
