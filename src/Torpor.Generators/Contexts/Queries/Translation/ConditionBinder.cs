using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Contexts.Queries.Language;

namespace Torpor.Generators.Contexts.Queries.Translation;

/// <summary>
/// Binds the condition of one <c>where</c> clause to the criteria calls that express it. A
/// condition that gives <see langword="null"/> has left its findings in the binding.
/// </summary>
internal sealed class ConditionBinder(
    ContextEntity entity,
    MemberResolver members,
    ValueResolver values,
    ConstantResolver constants,
    QueryBinding binding
)
{
    private readonly CriteriaCalls _calls = new(entity);
    private readonly NullSemantics _nulls = new();

    public string? Bind(QueryCondition condition)
    {
        var bound = Bind(condition, negations: 0);

        if (bound is not null)
        {
            foreach (var warning in _nulls.Findings(condition))
            {
                binding.Warn(warning);
            }
        }

        return bound;
    }

    private string? Bind(QueryCondition condition, int negations) =>
        condition switch
        {
            JunctionCondition junction => Junction(junction, negations),
            NegationCondition negation => Bind(negation.Term, negations + 1) is { } term
                ? CriteriaCalls.Not(term)
                : null,
            MembershipCondition membership => Membership(membership, negations),
            ComparisonCondition comparison => Comparison(comparison, negations),
            _ => null,
        };

    private string? Junction(JunctionCondition junction, int negations)
    {
        var terms = new List<string?>();

        foreach (var term in junction.Terms.TakeWhile(_ => !binding.IsStopped))
        {
            terms.Add(Bind(term, negations));
        }

        return terms.Count == junction.Terms.Count && terms.All(term => term is not null)
            ? CriteriaCalls.Junction(junction.IsOr, terms.Select(term => term!).ToList())
            : null;
    }

    private string? Comparison(ComparisonCondition comparison, int negations) =>
        (comparison.Left, comparison.Right) switch
        {
            (NameOperand value, _) when values.IsVariable(value) => Entity(value),
            (_, NameOperand value) when values.IsVariable(value) => Entity(value),
            (MemberOperand member, NameOperand value) => Value(
                comparison,
                member,
                comparison.Operator,
                value,
                negations
            ),
            (NameOperand value, MemberOperand member) => Value(
                comparison,
                member,
                Mirrored(comparison.Operator),
                value,
                negations
            ),
            (MemberOperand member, LiteralOperand literal) => Value(
                comparison,
                member,
                comparison.Operator,
                literal,
                negations
            ),
            (LiteralOperand literal, MemberOperand member) => Value(
                comparison,
                member,
                Mirrored(comparison.Operator),
                literal,
                negations
            ),
            (MemberOperand member, NullOperand) => Null(comparison, member),
            (NullOperand, MemberOperand member) => Null(comparison, member),
            (MemberOperand, MemberOperand) => Stop(
                comparison.Range,
                "a comparison of two members",
                "compare a member with a parameter"
            ),
            _ => Stop(
                comparison.Range,
                "a comparison of no member",
                "write a member of the range variable on one side"
            ),
        };

    private string? Entity(NameOperand value) =>
        Stop(
            value.Range,
            $"'{value.Text}' by itself",
            $"compare one of its members, such as '{value.Text}.Id'"
        );

    private string? Value(
        ComparisonCondition comparison,
        MemberOperand member,
        ComparisonOperator op,
        QueryOperand value,
        int negations
    )
    {
        if (members.Resolve(member) is not { } column)
        {
            MarkUsed(value);

            return null;
        }

        var isOrderTest = op is not (ComparisonOperator.Equal or ComparisonOperator.NotEqual);

        if (isOrderTest && column.IsEnum)
        {
            MarkUsed(value);

            return Stop(
                comparison.Range,
                $"ordering the enum '{members.Written(column)}'",
                "an enum stored as text would be compared by its text; test its values with '==' or 'Contains'"
            );
        }

        if (isOrderTest && column.ComparedType == "bool")
        {
            MarkUsed(value);

            return Stop(
                comparison.Range,
                $"ordering the bool '{members.Written(column)}'",
                "write '==' or '!='"
            );
        }

        var argument = value is LiteralOperand literal
            ? constants.Literal(literal, column)
            : values.Compared((NameOperand)value, column);

        if (argument is not { } bound)
        {
            return null;
        }

        _nulls.Compared(
            comparison,
            column,
            members.Written(column),
            passesNull: op == ComparisonOperator.NotEqual,
            negations
        );

        return _calls.Compare(column, op, bound);
    }

    private void MarkUsed(QueryOperand value)
    {
        if (value is NameOperand named)
        {
            values.MarkUsed(named);
        }
    }

    private string? Null(ComparisonCondition comparison, MemberOperand member)
    {
        if (comparison.Operator is not (ComparisonOperator.Equal or ComparisonOperator.NotEqual))
        {
            return Stop(comparison.Range, "ordering against null", "write '== null' or '!= null'");
        }

        if (members.Resolve(member) is not { } column)
        {
            return null;
        }

        _nulls.Tested(comparison, column);

        return _calls.IsNull(column, comparison.Operator == ComparisonOperator.NotEqual);
    }

    private string? Membership(MembershipCondition membership, int negations)
    {
        if (members.Resolve(membership.Item) is not { } column)
        {
            values.MarkUsed(membership.Values);

            return null;
        }

        if (values.Contained(membership.Values, column) is not { } collection)
        {
            return null;
        }

        _nulls.Compared(membership, column, members.Written(column), passesNull: false, negations);

        if (collection.Element is { Collection: not CollectionKind.Value })
        {
            binding.Guard(collection);
        }

        return _calls.In(column, collection);
    }

    private string? Stop(TextRange range, string construct, string instead)
    {
        binding.Stop(
            QueryFinding.Of(ContextDiagnostics.UnsupportedInQuery, range, construct, "; " + instead)
        );

        return null;
    }

    private static ComparisonOperator Mirrored(ComparisonOperator op) =>
        op switch
        {
            ComparisonOperator.Less => ComparisonOperator.Greater,
            ComparisonOperator.LessOrEqual => ComparisonOperator.GreaterOrEqual,
            ComparisonOperator.Greater => ComparisonOperator.Less,
            ComparisonOperator.GreaterOrEqual => ComparisonOperator.LessOrEqual,
            _ => op,
        };
}
