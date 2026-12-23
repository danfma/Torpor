using Torpor.Generators.Contexts.Queries.Language;

namespace Torpor.Generators.Contexts.Queries.Translation;

/// <summary>One argument of a call and the type it takes.</summary>
/// <param name="Call">The call as written.</param>
/// <param name="Signature">The function called.</param>
/// <param name="Index">The position of the argument.</param>
/// <param name="Type">The type the argument takes, as generated code names it.</param>
/// <param name="Same">The first argument, when this one takes its type.</param>
internal sealed record ArgumentPosition(
    CallOperand Call,
    FunctionSignature Signature,
    int Index,
    string Type,
    Subject? Same
)
{
    private const string GlobalPrefix = "global::";

    public static string Display(string type) =>
        type == FunctionTable.Same ? "any type" : type.Replace(GlobalPrefix, "");

    /// <summary>The first argument of <c>coalesce</c> fixes the type, so it takes any.</summary>
    public bool Accepts(string type) => Type == FunctionTable.Same || Type == type;

    public QueryFinding Mismatch(QueryOperand argument, string actual) =>
        QueryFinding.Of(
            ContextDiagnostics.WrongFunctionArguments,
            argument.Range,
            $"argument {Index + 1} of '{Signature.Name}' is '{actual}', but it takes '{Display(Type)}'"
        );
}
