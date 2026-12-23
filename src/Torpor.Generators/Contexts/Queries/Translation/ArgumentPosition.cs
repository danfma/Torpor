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

    /// <summary>The first argument of <c>coalesce</c> fixes the type, so it takes any.</summary>
    public bool Accepts(string type) => Type == FunctionTable.Same || Type == type;

    /// <summary>
    /// Whether it may be given what is stored through a converter: only the first argument of
    /// <c>coalesce</c> may, since what meets the result is bound as that column binds.
    /// </summary>
    public bool TakesConverted => Index == 0 && Signature.Result == FunctionTable.Same;

    /// <summary>Stops for an argument of another type, silently where it may mean a refused twin.</summary>
    public void RefuseType(QueryBinding binding, QueryOperand argument, string actual)
    {
        if (Signature.HasRefusedTwin)
        {
            binding.StopForARefusedDeclaration();

            return;
        }

        binding.Stop(
            QueryFinding.Of(
                ContextDiagnostics.WrongFunctionArguments,
                argument.Range,
                $"argument {Index + 1} of '{Signature.Name}' is '{actual}', but it takes '{Display(Type)}'"
            )
        );
    }

    public QueryFinding Converted(QueryOperand argument) =>
        QueryFinding.Of(
            ContextDiagnostics.WrongFunctionArguments,
            argument.Range,
            $"argument {Index + 1} of '{Signature.Name}' is '{argument.Text}', {WhyNot()}"
        );

    private string WhyNot() =>
        Same?.Column switch
        {
            { Storage: ColumnStorage.EnumMapping } =>
                "but the first is an enum, stored by name or by number as its mapping says, and the build does not check that two columns store it alike; give it a parameter or a constant, which are bound as the first is",
            { IsConverted: true } =>
                "but the first is stored through a converter; give it a parameter or a literal, which are bound as the first is",
            _ =>
                "which is stored through a converter, and a function reads what is stored; compare the member itself, or use [Sql]",
        };

    public static string Display(string type) =>
        type == FunctionTable.Same ? "any type" : type.Replace(GlobalPrefix, "");
}
