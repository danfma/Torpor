using Microsoft.CodeAnalysis.CSharp;
using Torpor.Generators.Mapping.Enums;

namespace Torpor.Generators.Contexts.Queries.Translation;

/// <summary>How a query writes the name of a constant.</summary>
internal static class EnumConstantSpelling
{
    /// <summary>The name as C# takes it: with <c>@</c> when it is a reserved word.</summary>
    public static string Written(this EnumConstant constant) =>
        SyntaxFacts.GetKeywordKind(constant.Name) == SyntaxKind.None
            ? constant.Name
            : "@" + constant.Name;
}
