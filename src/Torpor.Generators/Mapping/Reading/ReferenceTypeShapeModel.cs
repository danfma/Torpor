using System.Linq;
using System.Text.RegularExpressions;

namespace Torpor.Generators.Mapping.Reading;

/// <summary>
/// A reference type that has the shape (ADR-0022, Decision 2), as strings: the open definition, the
/// two state types and the property that reads each state's content, whether it is a union whose
/// constructors take non-nullable states, and its constraints, which close it over a target and a key.
/// </summary>
/// <param name="Definition">The qualified definition without its arity, <c>global::Shop.Kernel.Reference</c>.</param>
/// <param name="LoadedDefinition">The qualified loaded state, without its arity.</param>
/// <param name="LoadedProperty">The property of the loaded state that reads the target.</param>
/// <param name="UnloadedDefinition">The qualified key-only state, without its arity.</param>
/// <param name="UnloadedProperty">The property of the key-only state that reads the key.</param>
/// <param name="IsUnion">Whether the type carries the language's union attribute.</param>
/// <param name="StatesAreNullable">Whether its constructors take the states as <c>Nullable&lt;&gt;</c>.</param>
/// <param name="TargetName">The name of the definition's target type parameter, as its constraints spell it.</param>
/// <param name="KeyName">The name of the definition's key type parameter.</param>
/// <param name="Target">The constraints of the target type parameter.</param>
/// <param name="Key">The constraints of the key type parameter.</param>
internal sealed record ReferenceTypeShapeModel(
    string Definition,
    string LoadedDefinition,
    string LoadedProperty,
    string UnloadedDefinition,
    string UnloadedProperty,
    bool IsUnion,
    bool StatesAreNullable,
    string TargetName,
    string KeyName,
    ParameterConstraints Target,
    ParameterConstraints Key
)
{
    /// <summary>Gets whether the type is a union a <c>switch</c> over which needs a <c>null</c> arm to compile without a warning.</summary>
    public bool WarnsAboutNullability => IsUnion && !StatesAreNullable;

    /// <summary>The definition closed over a target and a key, with its states, as generated code names them.</summary>
    /// <param name="target">The qualified target type.</param>
    /// <param name="key">The qualified key type.</param>
    /// <returns>The strings of the closed type.</returns>
    public ReferenceStates Close(string target, string key) =>
        new(
            $"{Definition}<{target}, {key}>",
            $"{LoadedDefinition}<{target}>",
            LoadedProperty,
            $"{UnloadedDefinition}<{key}>",
            UnloadedProperty
        );

    /// <summary>
    /// Rule 4 (ADR-0022): the definition closed over the reference's target and key satisfies its
    /// constraints; the first one it breaks, or <see langword="null"/>. Decided on strings, from what
    /// the reader recorded of both types.
    /// </summary>
    /// <param name="facts">What the reader recorded of the target and the key.</param>
    /// <param name="targetDisplay">The target as messages show it.</param>
    /// <param name="keyDisplay">The key as messages show it.</param>
    public string? ConstraintProblem(
        ReferenceFacts facts,
        string targetDisplay,
        string keyDisplay
    ) =>
        Broken(Target, facts.Target, targetDisplay, facts)
        ?? Broken(Key, facts.Key, keyDisplay, facts);

    private string? Broken(
        ParameterConstraints constraints,
        TypeFacts argument,
        string display,
        ReferenceFacts facts
    )
    {
        if (constraints.IsReferenceType && argument.IsValueType)
        {
            return $"'{display}' is not a reference type, which the constraint 'where {constraints.Name} : class' requires";
        }

        if (constraints.IsValueType && !argument.IsValueType)
        {
            return $"'{display}' is not a value type, which the constraint 'where {constraints.Name} : struct' requires";
        }

        foreach (var constraint in constraints.Types)
        {
            var required = Substitute(constraint, facts);

            if (required != argument.Text && !argument.Implements.Contains(required))
            {
                return $"'{display}' does not satisfy the constraint 'where {constraints.Name} : {required.Replace("global::", "")}'";
            }
        }

        return null;
    }

    /// <summary>The constraint type with the definition's type parameters replaced by the closure's arguments.</summary>
    private string Substitute(string constraint, ReferenceFacts facts) =>
        Regex.Replace(
            constraint,
            @"\b(" + Regex.Escape(TargetName) + "|" + Regex.Escape(KeyName) + @")\b",
            match => match.Value == TargetName ? facts.Target.Text : facts.Key.Text
        );
}
