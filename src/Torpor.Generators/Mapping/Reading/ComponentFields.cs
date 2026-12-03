using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Mapping.Reading;

/// <summary>
/// The instance fields of a component struct. Struct fields, private ones included, survive in
/// reference assemblies (the runtime needs them for layout), so the build can check a component
/// mapping against them, unlike the private fields of an entity class.
/// </summary>
internal sealed class ComponentFields(INamedTypeSymbol component)
{
    private readonly ImmutableArray<IFieldSymbol> _fields = component
        .GetMembers()
        .OfType<IFieldSymbol>()
        .Where(field => !field.IsStatic && !field.IsConst)
        .ToImmutableArray();

    /// <summary>Whether the struct has an instance field with this name and exactly this type.</summary>
    public bool Declares(string name, ITypeSymbol type) =>
        _fields.Any(field =>
            field.Name == name && SymbolEqualityComparer.Default.Equals(field.Type, type)
        );

    /// <summary>Names of the instance fields that are not in <paramref name="mapped"/>.</summary>
    public IEnumerable<string> NotIn(IEnumerable<string> mapped)
    {
        var mappedNames = new HashSet<string>(mapped);

        return _fields.Select(field => field.Name).Where(name => !mappedNames.Contains(name));
    }
}
