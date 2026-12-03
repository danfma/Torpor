using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Mapping.Reading;

/// <summary>
/// The instance fields of a component struct. Struct fields, private ones included, survive in
/// reference assemblies (the runtime needs them for layout), and so do their nullable annotations,
/// so the build can check a component mapping against them, unlike the private fields of an entity
/// class.
/// </summary>
internal sealed class ComponentFields(INamedTypeSymbol component)
{
    private readonly ImmutableArray<IFieldSymbol> _fields = component
        .GetMembers()
        .OfType<IFieldSymbol>()
        .Where(field => !field.IsStatic && !field.IsConst)
        .ToImmutableArray();

    /// <summary>
    /// The instance field with this name and type, nullable annotations aside; null when the struct
    /// has none.
    /// </summary>
    public IFieldSymbol? Find(string name, ITypeSymbol type) =>
        _fields.FirstOrDefault(field =>
            field.Name == name && SymbolEqualityComparer.Default.Equals(field.Type, type)
        );

    /// <summary>Names of the instance fields that are not in <paramref name="mapped"/>.</summary>
    public IEnumerable<string> NotIn(IEnumerable<string> mapped)
    {
        var mappedNames = new HashSet<string>(mapped);

        return _fields.Select(field => field.Name).Where(name => !mappedNames.Contains(name));
    }

    /// <summary>
    /// Whether the mapped type agrees with the field's nullable annotation. Oblivious on either side
    /// (compiled without nullable annotations) is accepted; otherwise both must say the same.
    /// </summary>
    public static bool NullabilityAgrees(ITypeSymbol declared, ITypeSymbol mapped) =>
        declared.NullableAnnotation == NullableAnnotation.None
        || mapped.NullableAnnotation == NullableAnnotation.None
        || declared.NullableAnnotation == mapped.NullableAnnotation;
}
