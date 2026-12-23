using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Torpor.Generators.Pipeline;
using Torpor.Generators.Projections;
using Torpor.Generators.Projections.Reading;

namespace Torpor.Generators.Contexts.Queries;

/// <summary>
/// What reading the return type of a query method as a class to project rows into found
/// (ADR-0023, Decision 6): the projection, or <see langword="null"/> after a blocking finding, and
/// every finding, already located on the return type. Whether the type is a DTO at all is decided
/// when the query is bound, against the mapped entities.
/// </summary>
internal sealed record DtoReading(
    ProjectedType? Type,
    EquatableArray<PipelineDiagnostic> Diagnostics
)
{
    /// <summary>The method returns no class to read.</summary>
    public static DtoReading None { get; } = new(null, default);

    /// <summary>
    /// The projection of the class the method returns rows of. A return type that names no class
    /// (nothing, a scalar, a struct) has none; every finding is moved to the return type.
    /// </summary>
    public static DtoReading Of(
        IMethodSymbol method,
        MethodDeclarationSyntax syntax,
        Compilation compilation
    )
    {
        if (RowOf(method.ReturnType) is not { TypeKind: TypeKind.Class } row)
        {
            return None;
        }

        var anchor = SourceAnchor.Of(syntax.ReturnType);

        var reader = new ProjectedTypeReader(
            compilation,
            SourceSpan.Of(syntax.ReturnType)
                ?? new SourceSpan(syntax.SyntaxTree.FilePath, syntax.Span, default)
        );

        var type = reader.Read(row);

        return new DtoReading(
            type,
            EquatableArray.From(reader.Diagnostics.Select(diagnostic => diagnostic.At(anchor)))
        );
    }

    /// <summary>The type the rows are of: the argument of <c>ValueTask</c>, or of the <c>IList</c> inside it.</summary>
    private static ITypeSymbol? RowOf(ITypeSymbol returned)
    {
        if (returned is not INamedTypeSymbol { Arity: 1 } task)
        {
            return null;
        }

        var result = task.TypeArguments[0];

        return result is INamedTypeSymbol { Name: ContextNames.ListTypeName, Arity: 1 } list
            ? list.TypeArguments[0]
            : result;
    }
}
