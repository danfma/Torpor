using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Torpor.Generators.Mapping.Reading;

namespace Torpor.Generators.Contexts.Queries;

/// <summary>Annotations that do not ask another generator to implement a method.</summary>
internal static class InertQueryAttributes
{
    private static readonly IReadOnlyCollection<string> Namespaces =
    [
        "System.Diagnostics",
        "JetBrains.Annotations",
    ];

    private static readonly IReadOnlyCollection<string> Attributes =
    [
        "System.ObsoleteAttribute",
        "System.ComponentModel.EditorBrowsableAttribute",
        "System.Runtime.CompilerServices.MethodImplAttribute",
    ];

    public static bool Contains(AttributeData attribute)
    {
        if (attribute.AttributeClass is not { TypeKind: not TypeKind.Error } type)
        {
            return false;
        }

        var declaredIn = type.ContainingNamespace.ToDisplayString();

        return Attributes.Contains(ClrIdentity.MetadataNameOf(type))
            || Namespaces.Any(inert =>
                declaredIn == inert || declaredIn.StartsWith(inert + ".", StringComparison.Ordinal)
            );
    }
}
