using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Contexts.Queries.Language;

namespace Torpor.Generators.Contexts.Queries.Translation;

/// <summary>
/// Which function a call names, among the built-ins and those the context declares. A call that
/// gives <see langword="null"/> has left its finding in the binding.
/// </summary>
internal sealed class FunctionSignatures(
    IReadOnlyList<DeclaredFunction> declared,
    QueryBinding binding
)
{
    public FunctionSignature? Of(CallOperand call)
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

        var takes = candidates.Select(candidate =>
            $"{candidate.Parameters.Count} argument(s) ({string.Join(", ", candidate.Parameters.Select(ArgumentPosition.Display))})"
        );

        binding.Stop(
            QueryFinding.Of(
                ContextDiagnostics.WrongFunctionArguments,
                call.NameRange,
                $"'{candidates[0].Name}' takes {string.Join(" or ", takes)}, but {call.Arguments.Count} were given"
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
}
