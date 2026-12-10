namespace Torpor.Generators.Mapping.Reading;

/// <summary>
/// What an infrastructure assembly declares as its reference type (ADR-0022, Decision 2): nothing, a
/// type that does not have the shape (with the first failing rule), or a usable shape.
/// </summary>
internal sealed class ReferenceTypeDeclaration
{
    private ReferenceTypeDeclaration(
        ReferenceTypeShape? shape,
        string? problem,
        string display,
        bool isDeclared
    )
    {
        Shape = shape;
        Problem = problem;
        Display = display;
        IsDeclared = isDeclared;
    }

    /// <summary>Gets whether the assembly carries <c>[assembly: ReferenceType(...)]</c>.</summary>
    public bool IsDeclared { get; }

    /// <summary>Gets the type as it is shown in messages; empty when nothing is declared.</summary>
    public string Display { get; }

    /// <summary>Gets the first failing rule of the shape and what was found, or <see langword="null"/>.</summary>
    public string? Problem { get; }

    /// <summary>Gets the checked shape, or <see langword="null"/> when nothing is declared or the type is refused.</summary>
    public ReferenceTypeShape? Shape { get; }

    /// <summary>The declaration of an assembly that names no reference type.</summary>
    public static ReferenceTypeDeclaration None { get; } = new(null, null, "", false);

    /// <summary>A declared type that does not have the shape.</summary>
    public static ReferenceTypeDeclaration Refused(string display, string problem) =>
        new(null, problem, display, true);

    /// <summary>A declared type with the shape.</summary>
    public static ReferenceTypeDeclaration Accepted(string display, ReferenceTypeShape shape) =>
        new(shape, null, display, true);
}
