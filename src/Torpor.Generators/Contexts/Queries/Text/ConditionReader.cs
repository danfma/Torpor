using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Torpor.Generators.Contexts.Queries.Language;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts.Queries.Text;

/// <summary>
/// Reads the conditions and ordering keys of one query. A method that returns
/// <see langword="null"/> has set <see cref="Refusal"/> to what it could not read.
/// </summary>
internal sealed class ConditionReader(string variable)
{
    private const string Contains = "Contains";

    public QueryFinding? Refusal { get; private set; }

    public QueryCondition? Condition(ExpressionSyntax expression)
    {
        var range = SyntaxRanges.RangeOf(expression);

        switch (expression)
        {
            case ParenthesizedExpressionSyntax parenthesized:
                return Condition(parenthesized.Expression);

            case BinaryExpressionSyntax junction
                when junction.IsKind(SyntaxKind.LogicalAndExpression)
                    || junction.IsKind(SyntaxKind.LogicalOrExpression):
                return Junction(junction);

            case BinaryExpressionSyntax binary when OperatorOf(binary.Kind()) is { } comparison:
                return Operand(binary.Left) is { } left && Operand(binary.Right) is { } right
                    ? new ComparisonCondition(left, comparison, right, range)
                    : null;

            case PrefixUnaryExpressionSyntax not when not.IsKind(SyntaxKind.LogicalNotExpression):
                return Condition(not.Operand) is { } term
                    ? new NegationCondition(term, range)
                    : null;

            case InvocationExpressionSyntax
            {
                Expression: MemberAccessExpressionSyntax
                {
                    Name: IdentifierNameSyntax { Identifier.ValueText: Contains }
                } access,
                ArgumentList.Arguments: { Count: 1 } arguments
            } when !UnsupportedConstructs.Reads(access.Expression, variable):
                return Membership(access.Expression, arguments[0], expression);

            default:
                return Refuse<QueryCondition>(
                    StartsAtVariable(expression)
                    || expression is IdentifierNameSyntax or LiteralExpressionSyntax
                        ? UnsupportedConstructs.NoComparison(expression, variable)
                        : UnsupportedConstructs.Of(expression, variable)
                );
        }
    }

    public QueryOrdering? Ordering(OrderingSyntax ordering)
    {
        if (Operand(ordering.Expression) is not { } operand)
        {
            return null;
        }

        return operand is MemberOperand member
            ? new QueryOrdering(
                member,
                ordering.AscendingOrDescendingKeyword.IsKind(SyntaxKind.DescendingKeyword)
            )
            : Refuse<QueryOrdering>(
                UnsupportedConstructs.Of(
                    ordering.Expression,
                    $"ordering by '{ordering.Expression}'",
                    $"order by a member of the entity, such as '{variable}.Id'"
                )
            );
    }

    /// <summary>A chain of one operator is one junction, however it is nested or parenthesized.</summary>
    private JunctionCondition? Junction(BinaryExpressionSyntax junction)
    {
        var terms = new List<QueryCondition>();
        var pending = new Stack<ExpressionSyntax>();
        pending.Push(junction);

        while (pending.Count > 0)
        {
            var next = pending.Pop();

            if (next is ParenthesizedExpressionSyntax parenthesized)
            {
                pending.Push(parenthesized.Expression);
            }
            else if (next is BinaryExpressionSyntax same && same.IsKind(junction.Kind()))
            {
                pending.Push(same.Right);
                pending.Push(same.Left);
            }
            else if (Condition(next) is { } term)
            {
                terms.Add(term);
            }
            else
            {
                return null;
            }
        }

        return new JunctionCondition(
            junction.IsKind(SyntaxKind.LogicalOrExpression),
            EquatableArray.From(terms),
            SyntaxRanges.RangeOf(junction)
        );
    }

    private QueryCondition? Membership(
        ExpressionSyntax values,
        ArgumentSyntax argument,
        ExpressionSyntax call
    )
    {
        if (argument.NameColon is not null || !argument.RefKindKeyword.IsKind(SyntaxKind.None))
        {
            return Refuse<QueryCondition>(
                UnsupportedConstructs.Of(
                    argument,
                    $"'{argument}'",
                    $"write '{argument.Expression}' alone"
                )
            );
        }

        if (
            Operand(values) is not { } collection
            || Operand(argument.Expression) is not { } element
        )
        {
            return null;
        }

        return collection is NameOperand value && element is MemberOperand member
            ? new MembershipCondition(value, member, SyntaxRanges.RangeOf(call))
            : Refuse<QueryCondition>(
                UnsupportedConstructs.Of(
                    call,
                    $"'{call}'",
                    $"write 'values.Contains({variable}.Member)', where 'values' is a parameter"
                )
            );
    }

    private QueryOperand? Operand(ExpressionSyntax expression)
    {
        var range = SyntaxRanges.RangeOf(expression);
        var text = expression.ToString();

        if (expression is ParenthesizedExpressionSyntax parenthesized)
        {
            return Operand(parenthesized.Expression);
        }

        if (expression.IsKind(SyntaxKind.NullLiteralExpression))
        {
            return new NullOperand(text, range);
        }

        if (LiteralReader.Read(expression) is { } literal)
        {
            return literal;
        }

        if (NamesOf(expression) is not { } names)
        {
            return Refuse<QueryOperand>(UnsupportedConstructs.Of(expression, variable));
        }

        // The variable alone is a name like any other here: the binder, which knows the
        // parameters, says whether it stands for one of them or for the entity.
        return names[0].Text == variable && names.Count > 1
            ? new MemberOperand(EquatableArray.From(names.Skip(1)), text, range)
            : new NameOperand(EquatableArray.From(names), text, range);
    }

    /// <summary>The names of <c>a.b.c</c>; <see langword="null"/> for anything else.</summary>
    internal static List<QueryName>? NamesOf(ExpressionSyntax expression)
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

    private bool StartsAtVariable(ExpressionSyntax expression) =>
        NamesOf(expression) is { } names && names[0].Text == variable;

    private T? Refuse<T>(QueryFinding finding)
        where T : class
    {
        Refusal ??= finding;

        return null;
    }

    private static ComparisonOperator? OperatorOf(SyntaxKind kind) =>
        kind switch
        {
            SyntaxKind.EqualsExpression => ComparisonOperator.Equal,
            SyntaxKind.NotEqualsExpression => ComparisonOperator.NotEqual,
            SyntaxKind.LessThanExpression => ComparisonOperator.Less,
            SyntaxKind.LessThanOrEqualExpression => ComparisonOperator.LessOrEqual,
            SyntaxKind.GreaterThanExpression => ComparisonOperator.Greater,
            SyntaxKind.GreaterThanOrEqualExpression => ComparisonOperator.GreaterOrEqual,
            _ => null,
        };
}
