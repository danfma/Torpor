using Microsoft.CodeAnalysis;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Projections.Reading;

/// <summary>
/// The uses of <c>Transformers.AliasToBean&lt;T&gt;()</c> the generator cannot replace (ADR-0006,
/// Decision 7). Each message names what to change; the first three also name the two ways out,
/// which the run-time error of the call that was not replaced repeats.
/// </summary>
internal static class ProjectionDiagnostics
{
    private const string Category = "Torpor.Projections";

    private const string WaysOut =
        "call AliasToBean<T>() where T is a concrete class and pass the ResultTransformer<T> down, "
        + "or implement IProjection<T> by hand and pass ResultTransformer<T>.Generated<TProjection>()";

    public static readonly DiagnosticDescriptor OpenGenericType = new(
        "TORP0044",
        "AliasToBean type argument is not concrete",
        "Transformers.AliasToBean<{0}>() cannot be replaced at build time because '{0}' is not a concrete type here; "
            + WaysOut,
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor NotACall = new(
        "TORP0045",
        "AliasToBean is referenced without being called",
        "Transformers.AliasToBean<{0}> is used as a method group, which cannot be replaced at build time; "
            + WaysOut,
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor NotInterceptable = new(
        "TORP0046",
        "AliasToBean call cannot be intercepted",
        "This Transformers.AliasToBean<{0}>() call cannot be replaced at build time (for example inside an expression tree); "
            + WaysOut,
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor InaccessibleType = new(
        "TORP0047",
        "Projected type is not accessible to the generated code",
        "Type '{0}' is not accessible to the generated projection; declare it and its type arguments internal or public, outside private, protected and file types",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor AbstractType = new(
        "TORP0048",
        "Projected type is abstract",
        "Type '{0}' is abstract, so no row can become one; project a concrete class",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor NoPublicConstructor = new(
        "TORP0049",
        "Projected type has no public constructor",
        "Type '{0}' has no public constructor the generated projection can call; project a DTO, or read the entity with AddEntity<T>()",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor NotAClass = new(
        "TORP0050",
        "Projected type is not a class",
        "'{0}' is not a class with members to fill; project a concrete class or record, or read a single column with List<T>() or UniqueResult<T>()",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor AmbiguousConstructor = new(
        "TORP0051",
        "Projected type has more than one candidate constructor",
        "Type '{0}' has {1} public constructors and none is the primary constructor of a record declared in this project; leave one public constructor",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor SharedColumnName = new(
        "TORP0052",
        "Two members accept the same column name",
        "Members '{0}' and '{1}' of '{2}' both accept column '{3}' (names are compared ignoring letter case), so a column could fill either",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor HiddenRequiredMember = new(
        "TORP0054",
        "Required member is not public",
        "Required member '{0}' of '{1}' is not public with a public setter, and the generated projection fills public members only; make it public, or mark the constructor [SetsRequiredMembers]",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    /// <summary>
    /// Reported but not blocking, like TORP0020: a project that cannot annotate the type may lower
    /// or suppress it, and the member then reads NULL as null.
    /// </summary>
    public static readonly DiagnosticDescriptor ObliviousMember = new(
        "TORP0053",
        "Member nullability is unknown",
        "Nullability of member '{0}' of '{1}' is unknown because nullable annotations are disabled where it is declared; enable nullable reference types (#nullable enable) there",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: [PipelineDiagnostic.NonBlockingTag]
    );
}
