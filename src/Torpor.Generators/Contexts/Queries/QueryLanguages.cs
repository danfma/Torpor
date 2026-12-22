using System.Linq;
using Microsoft.CodeAnalysis;
using Torpor.Generators.Mapping.Reading;

namespace Torpor.Generators.Contexts.Queries;

/// <summary>The attributes that say which language a query is written in.</summary>
internal static class QueryLanguages
{
    private static readonly string[] Attributes =
    [
        ContextNames.QueryAttribute,
        ContextNames.SqlAttribute,
    ];

    public static bool Declares(AttributeData attribute) =>
        attribute.AttributeClass is { TypeKind: not TypeKind.Error } type
        && Attributes.Contains(ClrIdentity.MetadataNameOf(type));
}
