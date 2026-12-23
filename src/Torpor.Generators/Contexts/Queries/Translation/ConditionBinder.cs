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
    FunctionBinder functions,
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
            FunctionCondition function => Function(function, negations),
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

    private string? Function(FunctionCondition function, int negations)
    {
        if (functions.Bind(function.Call) is not { } subject)
        {
            return null;
        }

        if (!function.Call.ReadsTheRow)
        {
            return Stop(
                function.Range,
                $"'{function.Call.Text}', a condition that reads no member,",
                "give it a member of the range variable"
            );
        }

        // What a converter stores is no condition, though its domain type is bool.
        if (
            !subject.IsCondition
            && (subject.Column.ComparedType != "bool" || subject.Column.IsConverted)
        )
        {
            return Stop(
                function.Range,
                $"'{function.Call.Text}' as a condition",
                "compare it with a value"
            );
        }

        if (subject.NullColumn is { } nullable)
        {
            _nulls.Compared(
                function,
                nullable,
                members.Written(nullable),
                passesNull: false,
                negations
            );
        }

        return subject.IsCondition ? subject.Code : CriteriaCalls.IsTrue(subject.Code);
    }

    private string? Comparison(ComparisonCondition comparison, int negations)
    {
        var (left, right) = (comparison.Left, comparison.Right);

        if ((Variable(left) ?? Variable(right)) is { } variable)
        {
            return Entity(variable);
        }

        // A call that is no function says so before anything is said of the comparison.
        foreach (var call in new[] { left, right }.OfType<CallOperand>())
        {
            if (!call.ReadsTheRow && functions.Bind(call) is null)
            {
                values.MarkUsed(left);
                values.MarkUsed(right);

                return null;
            }
        }

        return (left.ReadsTheRow, right.ReadsTheRow) switch
        {
            (true, true) => Stop(
                comparison.Range,
                "a comparison of two members",
                "compare a member with a parameter"
            ),
            (true, false) => Value(comparison, left, comparison.Operator, right, negations),
            (false, true) => Value(
                comparison,
                right,
                Mirrored(comparison.Operator),
                left,
                negations
            ),
            _ => Stop(
                comparison.Range,
                "a comparison of no member",
                "write a member of the range variable on one side"
            ),
        };
    }

    private NameOperand? Variable(QueryOperand operand) =>
        operand is NameOperand name && values.IsVariable(name) ? name : null;

    private string? Entity(NameOperand value) =>
        Stop(
            value.Range,
            $"'{value.Text}' by itself",
            $"compare one of its members, such as '{value.Text}.Id'"
        );

    private Subject? SubjectOf(QueryOperand operand)
    {
        if (operand is CallOperand call)
        {
            return functions.Bind(call);
        }

        var member = (MemberOperand)operand;

        return members.Resolve(member) is { } column
            ? Subject.Of(entity, column, members.Written(column))
            : null;
    }

    private string? Value(
        ComparisonCondition comparison,
        QueryOperand row,
        ComparisonOperator op,
        QueryOperand value,
        int negations
    )
    {
        if (value is CallOperand other)
        {
            return Stop(
                other.Range,
                $"'{other.Text}' compared with a member",
                "compute the value before the call and pass it as a parameter"
            );
        }

        if (value is NullOperand)
        {
            return Null(comparison, row);
        }

        if (SubjectOf(row) is not { } subject)
        {
            values.MarkUsed(value);

            return null;
        }

        if (IsRefused(comparison, subject, op))
        {
            values.MarkUsed(value);

            return null;
        }

        var column = subject.Column;

        var argument = value is LiteralOperand literal
            ? constants.Literal(literal, column, subject.Written)
            : values.Compared((NameOperand)value, subject);

        if (argument is not { } bound)
        {
            return null;
        }

        if (subject.NullColumn is { } nullable)
        {
            _nulls.Compared(
                comparison,
                nullable,
                members.Written(nullable),
                passesNull: op == ComparisonOperator.NotEqual,
                negations
            );
        }

        return CriteriaCalls.Compare(subject.Code, op, bound);
    }

    /// <summary>A condition is compared with nothing, and an enum or a bool has no order.</summary>
    private bool IsRefused(ComparisonCondition comparison, Subject subject, ComparisonOperator op)
    {
        var isOrderTest = op is not (ComparisonOperator.Equal or ComparisonOperator.NotEqual);

        var refusal = subject switch
        {
            { IsCondition: true } => (
                $"'{subject.Written}' compared with a value",
                "write the condition alone, or '!' before it"
            ),
            { Column.IsEnum: true } when isOrderTest => (
                $"ordering the enum '{subject.Written}'",
                "an enum stored as text would be compared by its text; test its values with '==' or 'Contains'"
            ),
            { Column.ComparedType: "bool" } when isOrderTest => (
                $"ordering the bool '{subject.Written}'",
                "write '==' or '!='"
            ),
            _ => ((string Construct, string Instead)?)null,
        };

        if (refusal is not { } found)
        {
            return false;
        }

        Stop(comparison.Range, found.Construct, found.Instead);

        return true;
    }

    private string? Null(ComparisonCondition comparison, QueryOperand row)
    {
        if (comparison.Operator is not (ComparisonOperator.Equal or ComparisonOperator.NotEqual))
        {
            return Stop(comparison.Range, "ordering against null", "write '== null' or '!= null'");
        }

        if (SubjectOf(row) is not { } subject)
        {
            return null;
        }

        if (subject.IsCondition)
        {
            return Stop(
                comparison.Range,
                $"'{subject.Written}' compared with null",
                "test its member with '== null'"
            );
        }

        if (subject.NullColumn is { } nullable)
        {
            _nulls.Tested(comparison, nullable);
        }

        return CriteriaCalls.IsNull(
            subject.Code,
            comparison.Operator == ComparisonOperator.NotEqual
        );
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

        binding.TakenByContains(collection);

        return _calls.In(column, collection, values.LocalOf(collection));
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
