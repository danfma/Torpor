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
    MemberResolver members,
    ValueResolver values,
    ConstantResolver constants,
    QueryBinding binding
)
{
    public const string Functions = "global::Torpor.Sessions.Queries.Criteria.Functions";

    private readonly ArgumentRules _arguments = new(entity, constants, values);

    public Subject? Bind(CallOperand call)
    {
        if (SignatureOf(call) is not { } signature)
        {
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
                return null;
            }

            codes.Add(code);

            // C#'s own operator is translated for text only; coalesce(a, b) takes any type.
            if (
                i == 0
                && call.Form == CallForm.Coalescing
                && column?.Column.ComparedType != "string"
            )
            {
                return Mismatch(call, signature, column!);
            }

            if (column is not null)
            {
                arguments.Add(column);
            }
        }

        return SubjectOf(call, signature, codes, arguments);
    }

    private Subject? Mismatch(CallOperand call, FunctionSignature signature, Subject first)
    {
        var position = new ArgumentPosition(call, signature, 0, "string", null);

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
            NameOperand name => _arguments.Named(position, name, binding) is { } code
                ? (code, null)
                : null,
            LiteralOperand literal => _arguments.Literal(position, literal, binding) is { } code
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

        var subject = new Subject(
            column,
            $"{entity.ColumnsType}.{column.Name}",
            members.Written(column),
            $"'{entity.Name}.{column.Name}'",
            column.IsNullable ? column : null
        );

        return position.Accepts(column.ComparedType)
            ? (subject.Code, subject)
            : Mismatch(position, member, column.ComparedTypeDisplay);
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

        return position.Accepts(subject.Column.ComparedType)
            ? (subject.Code, subject)
            : Mismatch(position, nested, subject.Column.ComparedTypeDisplay);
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
        var joined = string.Join(", ", codes);

        var code =
            signature.Kind == FunctionKind.Declared
                ? $"{Functions}.Call<{entity.Type}, {signature.Result}>({string.Join(", ", new[] { Microsoft.CodeAnalysis.CSharp.SymbolDisplay.FormatLiteral(signature.Factory, quote: true) }.Concat(codes))})"
                : $"{Functions}.{signature.Factory}({joined})";

        var isSame = signature.Result == FunctionTable.Same;

        var column = isSame
            ? read[0].Column
            : new ContextColumn(
                call.Text,
                signature.Result,
                true,
                -1,
                null,
                null,
                null,
                false,
                null
            );

        var nullable = read.Select(argument => argument.NullColumn)
            .OfType<ContextColumn>()
            .Distinct()
            .ToList();

        // A null goes through a built-in, but not through coalesce, and a declared function says nothing.
        var propagates =
            signature.Kind != FunctionKind.Declared && !isSame && signature.Factory != "Coalesce";

        return new Subject(
            column,
            code,
            call.Text,
            $"'{call.Text}'",
            propagates && nullable.Count == 1 ? nullable[0] : null,
            signature.Kind == FunctionKind.Condition
        );
    }

    private FunctionSignature? SignatureOf(CallOperand call)
    {
        var candidates = CandidatesOf(call);

        if (candidates.Count == 0)
        {
            Unknown(call);

            return null;
        }

        var signature = candidates.FirstOrDefault(candidate =>
            candidate.Parameters.Count == call.Arguments.Count
        );

        if (signature is not null)
        {
            return signature;
        }

        var first = candidates[0];

        binding.Stop(
            QueryFinding.Of(
                ContextDiagnostics.WrongFunctionArguments,
                call.NameRange,
                $"'{first.Name}' takes {first.Parameters.Count} argument(s) ({string.Join(", ", first.Parameters.Select(ArgumentPosition.Display))}), but {call.Arguments.Count} were given"
            )
        );

        return null;
    }

    private List<FunctionSignature> CandidatesOf(CallOperand call) =>
        call.Form switch
        {
            CallForm.Coalescing => [FunctionTable.Coalescing],
            CallForm.Member => FunctionTable.Members.Where(f => f.Name == call.Name).ToList(),
            _ => FunctionTable
                .SqlStyle.Where(function => function.Name == call.Name)
                .Concat(
                    declared.Where(function => function.Name == call.Name).Select(FunctionTable.Of)
                )
                .ToList(),
        };

    /// <summary>
    /// A qualified name is a function only where a declaration uses its schema; anything else is
    /// the call of C# it looks like.
    /// </summary>
    private void Unknown(CallOperand call)
    {
        if (
            call.Otherwise is { } otherwise
            && !declared.Any(function =>
                function.Schema is { } schema
                && call.Name.StartsWith(schema + ".", System.StringComparison.Ordinal)
            )
        )
        {
            binding.Stop(otherwise);

            return;
        }

        var known = FunctionTable
            .SqlStyle.Select(function => function.Name)
            .Concat(declared.Select(function => $"{function.Name} (declared)").Distinct());

        binding.Stop(
            QueryFinding.Of(
                ContextDiagnostics.UnknownSqlFunction,
                call.NameRange,
                call.Name,
                string.Join(", ", known)
            )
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
