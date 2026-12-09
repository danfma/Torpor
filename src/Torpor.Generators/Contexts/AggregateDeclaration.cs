using System;
using Torpor.Generators.Pipeline;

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

    /// <summary>The repository property when no override names it: the entity's name followed by <c>s</c>.</summary>
    public string DefaultPropertyName => EntityName + "s";

    /// <summary>The repository class when no override names it: the entity's name followed by <c>Repository</c>.</summary>
    public string DefaultRepositoryName => EntityName + RepositorySuffix;

    /// <summary>The repository property: the override, or the entity's name followed by <c>s</c>.</summary>
    public string PropertyName => Property ?? DefaultPropertyName;

    /// <summary>The nested repository class: the override, or the entity's name followed by <c>Repository</c>.</summary>
    public string RepositoryName => Repository ?? DefaultRepositoryName;

    /// <summary>
    /// The field of the context that keeps the repository once it was asked for: the property's
    /// name with its first letter in lower case, after <c>_</c> (<c>People</c> gives <c>_people</c>).
    /// </summary>
    public string FieldName =>
        PropertyName.Length == 0
            ? "_"
            : "_" + char.ToLowerInvariant(PropertyName[0]) + PropertyName.Substring(1);

    /// <summary>Whether a class name reads as a repository's: a stem, which names the entity, and the suffix.</summary>
    public static bool IsNamedAsARepository(string name) =>
        name.Length > RepositorySuffix.Length
        && name.EndsWith(RepositorySuffix, StringComparison.Ordinal);

    /// <summary>The entity a repository class is named after: <c>OrderRepository</c> gives <c>Order</c>.</summary>
    public static string EntityNamedBy(string repository) =>
        repository.Substring(0, repository.Length - RepositorySuffix.Length);
}
