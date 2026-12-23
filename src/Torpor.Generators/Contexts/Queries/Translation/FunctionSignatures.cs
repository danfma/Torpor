using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Contexts.Queries.Language;

namespace Torpor.Generators.Contexts.Queries.Translation;

/// <summary>
/// Which function a call names, among the built-ins and those the context declares. A call that
/// gives <see langword="null"/> has stopped the binding, with its finding unless the function is
/// one a refused <c>[SqlFunction]</c> meant to declare.
/// </summary>
internal sealed class FunctionSignatures(
    IReadOnlyList<DeclaredFunction> declared,
    IReadOnlyList<RefusedFunction> refused,
    QueryBinding binding
)
{
    public FunctionSignature? Of(CallOperand call)
    {
        var candidates = CandidatesOf(call);

        var signature = candidates.FirstOrDefault(candidate =>
            candidate.Parameters.Count == call.Arguments.Count
        );

        if (signature is not null)
        {
            // The call may mean the refused one, so what it cannot do is not said of the query.
            if (IsRefusedDeclaration(call, hasNoOther: false))
            {
                binding.MarkAsCallingARefusedDeclaration();
            }

            return signature;
        }

        if (IsRefusedDeclaration(call, hasNoOther: candidates.Count == 0))
        {
            binding.StopForARefusedDeclaration();

            return null;
        }

        if (candidates.Count == 0)
        {
            Unknown(call);

            return null;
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

    /// <summary>
    /// Only a call by name, as SQL writes it, can reach a declaration. Where nothing else has the
    /// name, any number of arguments means the refused one.
    /// </summary>
    private bool IsRefusedDeclaration(CallOperand call, bool hasNoOther) =>
        call.Form is not (CallForm.Coalescing or CallForm.Member)
        && refused.Any(function =>
            function.Name == call.Name && (hasNoOther || function.Arguments == call.Arguments.Count)
        );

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
