using System.Collections.Generic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Torpor.Generators.Contexts.Queries.Language;

namespace Torpor.Generators.Contexts.Queries.Text;

/// <summary>A path of members as the text writes it.</summary>
internal static class MemberPath
{
    /// <summary>The names of <c>a.b.c</c>; <see langword="null"/> for anything else.</summary>
    public static List<QueryName>? NamesOf(ExpressionSyntax expression)
    {
        var names = new List<QueryName>();

        while (
            expression is MemberAccessExpressionSyntax { Name: IdentifierNameSyntax name } access
            && access.IsKind(SyntaxKind.SimpleMemberAccessExpression)
        )
        {
            names.Add(SyntaxRanges.NameOf(name.Identifier));
            expression = access.Expression;
        }

        if (expression is not IdentifierNameSyntax head)
        {
            return null;
        }

        names.Add(SyntaxRanges.NameOf(head.Identifier));
        names.Reverse();

        return names;
    }
}
