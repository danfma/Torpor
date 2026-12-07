using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Torpor.Layout;

namespace Torpor.Generators.Mapping.Reading;

/// <summary>
/// Finds the <c>LazyRef&lt;T, TId&gt;</c> that <c>Torpor.Domain</c> generated into a domain assembly
/// (ADR-0008, Decision 2): the struct of that name and arity in a namespace named
/// <c>LazyLoading</c>, and checks the private layout the infrastructure writes. Struct fields stay
/// in reference assemblies (ADR-0003, finding 2), so the check works on the domain's reference
/// assembly.
/// </summary>
internal static class LazyRefs
{
    /// <summary>The generated structs of the assembly; one is expected.</summary>
    public static IReadOnlyList<INamedTypeSymbol> In(IAssemblySymbol assembly)
    {
        var found = new List<INamedTypeSymbol>();

        Collect(assembly.GlobalNamespace, found);

        return found;
    }

    /// <summary>
    /// Whether the struct has the fields <c>_id</c> (<c>TId</c>), <c>_hasId</c> (<c>bool</c>) and
    /// <c>_loader</c> (<c>Func&lt;TId, T?&gt;</c>), and the public <c>HasValue</c>, <c>Id</c>,
    /// <c>IsLoaded</c> and <c>Value</c>.
    /// </summary>
    public static bool HasExpectedLayout(INamedTypeSymbol lazyRef) =>
        lazyRef.IsValueType
        && FieldOf(lazyRef, LazyRefLayout.IdField) is { Type: ITypeParameterSymbol { Ordinal: 1 } }
        && FieldOf(lazyRef, LazyRefLayout.HasIdField)
            is { Type.SpecialType: SpecialType.System_Boolean }
        && FieldOf(lazyRef, LazyRefLayout.LoaderField) is { Type: INamedTypeSymbol loader }
        && IsLoaderOf(loader)
        && PropertyOf(lazyRef, LazyRefLayout.HasValueProperty) is not null
        && PropertyOf(lazyRef, LazyRefLayout.IdProperty) is not null
        && PropertyOf(lazyRef, LazyRefLayout.IsLoadedProperty) is not null
        && PropertyOf(lazyRef, LazyRefLayout.ValueProperty) is not null;

    private static void Collect(INamespaceSymbol @namespace, List<INamedTypeSymbol> found)
    {
        if (@namespace.Name == LazyRefLayout.NamespaceName)
        {
            found.AddRange(@namespace.GetTypeMembers(LazyRefLayout.TypeName, LazyRefLayout.Arity));
        }

        foreach (var child in @namespace.GetNamespaceMembers())
        {
            Collect(child, found);
        }
    }

    private static bool IsLoaderOf(INamedTypeSymbol loader) =>
        loader.Name == "Func"
        && loader.TypeArguments.Length == 2
        && loader.TypeArguments[0] is ITypeParameterSymbol { Ordinal: 1 }
        && loader.TypeArguments[1] is ITypeParameterSymbol { Ordinal: 0 };

    private static IFieldSymbol? FieldOf(INamedTypeSymbol type, string name) =>
        type.GetMembers(name).OfType<IFieldSymbol>().FirstOrDefault(field => !field.IsStatic);

    private static IPropertySymbol? PropertyOf(INamedTypeSymbol type, string name) =>
        type.GetMembers(name)
            .OfType<IPropertySymbol>()
            .FirstOrDefault(property =>
                property.DeclaredAccessibility == Accessibility.Public && !property.IsStatic
            );
}
