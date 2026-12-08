namespace Torpor.Generators.Contexts;

/// <summary>
/// One <c>[Aggregate(typeof(T))]</c> of a context: the entity (its CLR identity, its simple name
/// and how messages name it), the two optional overrides and where the attribute is.
/// </summary>
internal sealed record AggregateDeclaration(
    string EntityIdentity,
    string EntityName,
    string EntityDisplay,
    string? Property,
    string? Repository,
    SourceAnchor Attribute
)
{
    /// <summary>Suffix of a repository class: <c>Order</c> gives <c>OrderRepository</c>.</summary>
    public const string RepositorySuffix = "Repository";

    /// <summary>The repository property: the override, or the entity's name followed by <c>s</c>.</summary>
    public string PropertyName => Property ?? EntityName + "s";

    /// <summary>The nested repository class: the override, or the entity's name followed by <c>Repository</c>.</summary>
    public string RepositoryName => Repository ?? EntityName + RepositorySuffix;
}
