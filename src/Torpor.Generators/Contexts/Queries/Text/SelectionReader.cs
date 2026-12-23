using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Torpor.Generators.Contexts.Queries.Language;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts.Queries.Text;

/// <summary>
/// Reads the expression of <c>select</c> (ADR-0041, Decision 6): the range variable, a member of
/// it, or a <c>new</c> of members. A method that returns <see langword="null"/> may have set
/// <see cref="Refusal"/>.
/// </summary>
internal sealed class SelectionReader(string variable)
{
    public QueryFinding? Refusal { get; private set; }

    /// <summary>The selection; null for the range variable itself, and after a refusal.</summary>
    public QuerySelection? Read(ExpressionSyntax selected)
    {
        if (selected is ParenthesizedExpressionSyntax parenthesized)
        {
            return Read(parenthesized.Expression);
        }

        if (selected is IdentifierNameSyntax name && name.Identifier.ValueText == variable)
        {
            return null;
        }

        if (selected is ObjectCreationExpressionSyntax creation)
        {
            return Construction(creation);
        }

        return MemberOf(selected) is { } member
            ? new ValueSelection(member, member.Range)
            : Refuse(selected);
    }

    private ConstructionSelection? Construction(ObjectCreationExpressionSyntax creation)
    {
        var positional = creation.ArgumentList?.Arguments ?? default;
        var initializer = creation.Initializer;

        // One form or the other, as ADR-0041 lists them.
        if (
            initializer is not null
            && (positional.Count > 0 || !initializer.IsKind(SyntaxKind.ObjectInitializerExpression))
        )
        {
            Refuse(creation);

            return null;
        }

        var arguments = initializer is null
            ? Positional(positional)
            : Named(initializer.Expressions);

        if (arguments is null || arguments.Count == 0)
        {
            Refuse(creation);

            return null;
        }

        return new ConstructionSelection(
            new QueryName(
                TypeNameText.WithoutTypeArguments(NameOf(creation.Type)),
                SyntaxRanges.RangeOf(creation.Type)
            ),
            EquatableArray.From(arguments),
            initializer is not null,
            SyntaxRanges.RangeOf(creation)
        );
    }

    private List<SelectedArgument>? Positional(IEnumerable<ArgumentSyntax> arguments)
    {
        var selected = new List<SelectedArgument>();

        foreach (var argument in arguments)
        {
            // A function is the first thing to say, however the argument that holds it is written.
            if (
                !Calls(argument.Expression)
                && (
                    argument.NameColon is not null
                    || !argument.RefKindKeyword.IsKind(SyntaxKind.None)
                )
            )
            {
                Refusal ??= UnsupportedConstructs.Of(
                    argument,
                    $"the argument '{argument}'",
                    "pass the member by position"
                );

                return null;
            }

            if (MemberOf(argument.Expression) is not { } value)
            {
                Refuse(argument.Expression);

                return null;
            }

            selected.Add(new SelectedArgument(value, null));
        }

        return selected;
    }

    private List<SelectedArgument>? Named(IEnumerable<ExpressionSyntax> assignments)
    {
        var selected = new List<SelectedArgument>();

        foreach (var expression in assignments)
        {
            if (
                expression
                    is not AssignmentExpressionSyntax
                    {
                        RawKind: (int)SyntaxKind.SimpleAssignmentExpression,
                        Left: IdentifierNameSyntax member,
                        Right: var right,
                    }
                || MemberOf(right) is not { } value
            )
            {
                Refuse(expression);

                return null;
            }

            selected.Add(new SelectedArgument(value, SyntaxRanges.NameOf(member.Identifier)));
        }

        return selected;
    }

    /// <summary>The path through the range variable an expression is, or null for anything else.</summary>
    private MemberOperand? MemberOf(ExpressionSyntax expression)
    {
        while (expression is ParenthesizedExpressionSyntax parenthesized)
        {
            expression = parenthesized.Expression;
        }

        var names = MemberPath.NamesOf(expression);

        return names is { Count: > 1 } && names[0].Text == variable
            ? new MemberOperand(
                EquatableArray.From(names.Skip(1)),
                expression.ToString(),
                SyntaxRanges.RangeOf(expression)
            )
            : null;
    }

    private QuerySelection? Refuse(ExpressionSyntax expression)
    {
        Refusal ??= UnsupportedConstructs.Of(
            expression,
            $"the projection '{expression}'",
            Calls(expression)
                ? "select the column and apply the function to the result in C#, or write the statement in [Sql]"
                : $"write 'select {variable}', 'select {variable}.Member' or 'select new T(...)' of members"
        );

        return null;
    }

    /// <summary>The type as its tokens write it: the spaces and line breaks between them are not its name.</summary>
    private static string NameOf(TypeSyntax type) =>
        string.Concat(type.DescendantTokens().Select(token => token.Text));

    /// <summary>Whether a function or method is applied somewhere in the expression.</summary>
    private static bool Calls(ExpressionSyntax expression) =>
        expression.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>().Any();
}
