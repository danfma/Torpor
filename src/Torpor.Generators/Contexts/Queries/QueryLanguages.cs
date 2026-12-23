using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Torpor.Generators.Mapping.Reading;

namespace Torpor.Generators.Contexts.Queries;

/// <summary>The attributes that say which language a query is written in.</summary>
internal static class QueryLanguages
{
    private static readonly (string Attribute, string Name)[] Languages =
    [
        (ContextNames.QueryAttribute, "[Query]"),
        (ContextNames.SqlAttribute, "[Sql]"),
    ];

    public static bool Declares(AttributeData attribute) => NameOf(attribute) is not null;

    /// <summary>The languages a method names, each once, in the order they are listed here.</summary>
    public static IReadOnlyList<string> Of(IMethodSymbol method)
    {
        var declared = method.GetAttributes().Select(NameOf).ToList();

        return
        [
            .. Languages.Select(language => language.Name).Where(name => declared.Contains(name)),
        ];
    }

    private static string? NameOf(AttributeData attribute)
    {
        if (attribute.AttributeClass is not { TypeKind: not TypeKind.Error } type)
        {
            return null;
        }

        var identity = ClrIdentity.MetadataNameOf(type);

        return Languages.FirstOrDefault(language => language.Attribute == identity).Name;
    }
}
