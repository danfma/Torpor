using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts;

/// <summary>
/// A partial class marked with <c>[Aggregate(typeof(T))]</c>: where it lives, the roots it lists
/// and, for each, the repository the user declared in it (nested, named <c>&lt;Entity&gt;Repository</c>).
/// Strings and spans only, so the pipeline compares it by value.
/// </summary>
internal sealed record ContextDeclaration(
    string? Namespace,
    string Name,
    string Accessibility,
    SourceSpan? Span,
    EquatableArray<RepositoryDeclaration> Repositories,
    EquatableArray<DeclaredFunction> Functions
);

/// <summary>
/// A database function declared with <c>[SqlFunction]</c> on the context: its SQL name, return type
/// and argument types, fully qualified (design spike).
/// </summary>
internal sealed record DeclaredFunction(
    string Name,
    string Returns,
    EquatableArray<string> Parameters
);

/// <summary>
/// One listed root: the entity's CLR identity, the nested repository class and context property
/// names, whether the user wrote a part of that class, and its partial methods without a body.
/// </summary>
internal sealed record RepositoryDeclaration(
    string EntityIdentity,
    string EntityDisplay,
    string ClassName,
    string PropertyName,
    bool IsUserDeclared,
    SourceSpan? AttributeSpan,
    EquatableArray<RepositoryMethod> Methods
);

/// <summary>
/// A partial method the generator implements. <see cref="Modifiers"/> and <see cref="Header"/>
/// are the declaration as the implementing part repeats it; <see cref="QueryPieces"/> map a
/// position in the query text back to the attribute argument.
/// </summary>
internal sealed record RepositoryMethod(
    string Name,
    string Modifiers,
    string Header,
    ResultShape Shape,
    string ResultType,
    string? ResultIdentity,
    EquatableArray<MethodParameter> Parameters,
    QueryKind Kind,
    string? Query,
    SourceSpan? MethodSpan,
    SourceSpan? QuerySpan,
    EquatableArray<QueryPiece> QueryPieces
);

/// <summary>
/// One string literal of a query argument: where its value sits in the whole query text, and
/// where it sits in the source. <see cref="IsExact"/> is false when escapes or a multi-line raw
/// string break the one-character-per-character mapping; the whole token is then reported.
/// </summary>
internal sealed record QueryPiece(
    int ValueStart,
    int ValueLength,
    int SourceStart,
    int SourceLength,
    bool IsExact
);

/// <summary>A parameter: its name, type (qualified, without nullability) and nullability.</summary>
internal sealed record MethodParameter(
    string Name,
    string Type,
    string Display,
    bool IsNullable,
    bool IsCancellationToken,
    SourceSpan? Span
);

/// <summary>How a method's return type says its result is read.</summary>
internal enum ResultShape
{
    /// <summary><c>ValueTask&lt;IList&lt;T&gt;&gt;</c>.</summary>
    List,

    /// <summary><c>ValueTask&lt;T?&gt;</c>: zero or one row.</summary>
    Optional,

    /// <summary><c>ValueTask&lt;T&gt;</c> of an entity: exactly one row.</summary>
    Single,

    /// <summary><c>ValueTask&lt;long&gt;</c>.</summary>
    Count,

    /// <summary><c>ValueTask&lt;bool&gt;</c>.</summary>
    Exists,

    /// <summary>Any other type: a diagnostic.</summary>
    Unsupported,
}

/// <summary>Where a method's query comes from.</summary>
internal enum QueryKind
{
    /// <summary>No attribute: the parameters are equality filters.</summary>
    Signature,

    /// <summary><c>[Query]</c>: a C# query expression.</summary>
    Query,

    /// <summary><c>[Sql]</c>.</summary>
    Sql,
}
