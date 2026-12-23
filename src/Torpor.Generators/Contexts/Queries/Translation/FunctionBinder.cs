using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Contexts.Queries.Language;

namespace Torpor.Generators.Contexts.Queries.Translation;

/// <summary>
/// Binds a call of a function to the criteria call that expresses it (ADR-0023, Decision 9). A
/// call that gives <see langword="null"/> has left its finding in the binding.
/// </summary>
internal sealed class FunctionBinder(
    ContextEntity entity,
    IReadOnlyList<DeclaredFunction> declared,
    IReadOnlyList<RefusedFunction> refused,
    MemberResolver members,
    ValueResolver values,
    ConstantResolver constants,
    QueryBinding binding
)
{
    private readonly ArgumentRules _arguments = new(entity, constants, values, binding);
    private readonly FunctionSignatures _signatures = new(declared, refused, binding);
    private readonly CriteriaCalls _calls = new(entity);

    public Subject? Bind(CallOperand call)
    {
        if (_signatures.Of(call) is not { } signature)
        {
            values.MarkUsed(call);

            return null;
        }

        var arguments = new List<Subject>();
        var codes = new List<string>();

        for (var i = 0; i < call.Arguments.Count; i++)
        {
            var expected =
                signature.Parameters[i] != FunctionTable.Same ? null : arguments.FirstOrDefault();

            var type = expected?.Column.ComparedType ?? signature.Parameters[i];
            var position = new ArgumentPosition(call, signature, i, type, expected);

            if (Argument(position) is not var (code, column))
            {
                values.MarkUsed(call);

                return null;
            }

            codes.Add(code);

            if (i == 0 && signature.FirstMustBe is { } only && column?.Column.ComparedType != only)
            {
                values.MarkUsed(call);

                return Mismatch(call, signature, only, column!);
            }

            if (column is not null)
            {
                arguments.Add(column);
            }
        }

        return SubjectOf(call, signature, codes, arguments);
    }

    private Subject? Mismatch(
        CallOperand call,
        FunctionSignature signature,
        string expected,
        Subject first
    )
    {
        var position = new ArgumentPosition(call, signature, 0, expected, null);

        binding.Stop(position.Mismatch(call.Arguments[0], first.Column.ComparedTypeDisplay));

        return null;
    }

    /// <summary>The argument's code, and what it reads when it is a column or a result of one.</summary>
    private (string Code, Subject? Read)? Argument(ArgumentPosition position)
    {
        var argument = position.Call.Arguments[position.Index];

        var isFirstOfSame =
            position.Index == 0 && position.Signature.Parameters[0] == FunctionTable.Same;

        if (isFirstOfSame && !argument.ReadsTheRow)
        {
            return Stop(
                argument,
                $"'{position.Call.Text}', whose first argument is no member,",
                "write the member first"
            );
        }

        return argument switch
        {
            MemberOperand member => Column(position, member),
            CallOperand nested => Result(position, nested),
            NameOperand name when values.IsVariable(name) => Stop(
                name,
                $"'{name.Text}' by itself",
                $"pass one of its members, such as '{name.Text}.Id'"
            ),
            NameOperand name => _arguments.Named(position, name) is { } code ? (code, null) : null,
            LiteralOperand literal => _arguments.Literal(position, literal) is { } code
                ? (code, null)
                : null,
            _ => Stop(argument, "'null' as an argument", "test the member with '== null'"),
        };
    }

    private (string Code, Subject? Read)? Column(ArgumentPosition position, MemberOperand member)
    {
        if (members.Resolve(member) is not { } column)
        {
            return null;
        }

        var subject = Subject.Of(entity, column, members.Written(column));

        return Accepted(position, member, subject);
    }

    private (string Code, Subject? Read)? Result(ArgumentPosition position, CallOperand nested)
    {
        if (Bind(nested) is not { } subject)
        {
            return null;
        }

        if (subject.IsCondition)
        {
            return Stop(
                nested,
                $"the condition '{nested.Text}' as an argument",
                "test it by itself"
            );
        }

        return Accepted(position, nested, subject);
    }

    private (string Code, Subject? Read)? Accepted(
        ArgumentPosition position,
        QueryOperand argument,
        Subject subject
    )
    {
        if (!position.Accepts(subject.Column.ComparedType))
        {
            return Mismatch(position, argument, subject.Column.ComparedTypeDisplay);
        }

        // Beside a converted column, another column or result would be read in another form.
        var isMixed = position.Same?.Column.IsConverted == true;

        if (isMixed || subject.Column.IsConverted && !position.TakesConverted)
        {
            binding.Stop(position.Converted(argument));

            return null;
        }

        return (subject.Code, subject);
    }

    private (string Code, Subject? Read)? Mismatch(
        ArgumentPosition position,
        QueryOperand argument,
        string actual
    )
    {
        binding.Stop(position.Mismatch(argument, actual));

        return null;
    }

    private Subject SubjectOf(
        CallOperand call,
        FunctionSignature signature,
        IReadOnlyList<string> codes,
        List<Subject> read
    )
    {
        var column =
            signature.Result == FunctionTable.Same
                ? read[0].Column
                : ContextColumn.ForResult(call.Text, signature.Result);

        var nullable = read.Select(argument => argument.NullColumn)
            .OfType<ContextColumn>()
            .Distinct()
            .ToList();

        return new Subject(
            column,
            _calls.Function(signature, codes),
            call.Text,
            $"'{call.Text}'",
            signature.PropagatesNull && nullable.Count == 1 ? nullable[0] : null,
            signature.Kind == FunctionKind.Condition
        );
    }

    private (string Code, Subject? Read)? Stop(QueryOperand at, string construct, string instead)
    {
        binding.Stop(
            QueryFinding.Of(
                ContextDiagnostics.UnsupportedInQuery,
                at.Range,
                construct,
                "; " + instead
            )
        );

        return null;
    }
}
