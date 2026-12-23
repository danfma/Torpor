using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts;

/// <summary>
/// A parameter of a query method. <see cref="Type"/> is its type as generated code names it,
/// compared with a column's value type; <see cref="TypeIdentity"/> is the CLR type, which is what
/// two members of one name are told apart by; <see cref="TypeDisplay"/> is how messages name it.
/// <see cref="Element"/> is what an array or a collection holds, and <see cref="Fetched"/> the
/// entity of an <c>Association&lt;TEntity&gt;</c>, which a query fetches. <see cref="IsPage"/> says
/// it is a <c>Page</c>, nullable or not, which a query applies, and <see cref="IsOptional"/> that a
/// call may leave it out.
/// </summary>
internal sealed record QueryParameter(
    string Name,
    string Type,
    string TypeIdentity,
    string TypeDisplay,
    bool IsCancellationToken,
    bool IsByReference,
    bool IsNullable,
    SourceAnchor Span,
    QueryElement? Element = null,
    MappedEntityName? Fetched = null,
    bool IsPage = false,
    bool IsOptional = false
)
{
    /// <summary>Whether the parameter controls the query and is not a value it compares.</summary>
    public bool IsControl => IsCancellationToken || ShapesTheQuery;

    /// <summary>Whether it changes what the query returns: a page, or an association it fetches.</summary>
    public bool ShapesTheQuery => Fetched is not null || IsPage;
}
