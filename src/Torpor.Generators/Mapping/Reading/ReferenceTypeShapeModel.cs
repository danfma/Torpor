using System.Linq;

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
    /// Rule 4 (ADR-0022): closes the definition over the reference's target and key, which must
    /// satisfy its constraints, decided on strings from what the reader recorded of both types. The
    /// one place a reference type is closed, for a member and for the back-reference of a collection.
    /// </summary>
    /// <param name="facts">What the reader recorded of the target and the key.</param>
    /// <param name="target">The qualified target type.</param>
    /// <param name="key">The qualified key type.</param>
    /// <param name="targetDisplay">The target as messages show it.</param>
    /// <param name="keyDisplay">The key as messages show it.</param>
    /// <param name="problem">The first constraint it breaks; <see langword="null"/> when it closes.</param>
    /// <returns>The closed type, or <see langword="null"/> when a constraint is broken.</returns>
    public ReferenceStates? TryClose(
        ReferenceFacts facts,
        string target,
        string key,
        string targetDisplay,
        string keyDisplay,
        out string? problem
    )
    {
        problem = Broken(Target, facts.Target, targetDisplay, facts)
            ?? Broken(Key, facts.Key, keyDisplay, facts);

        return problem is null ? Close(target, key) : null;
    }

    private static string? Broken(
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

        if (constraints.IsUnmanaged && !argument.IsUnmanaged)
        {
            return $"'{display}' is not an unmanaged type, which the constraint 'where {constraints.Name} : unmanaged' requires";
        }

        if (constraints.HasConstructor && !argument.HasConstructor)
        {
            return $"'{display}' has no public parameterless constructor, which the constraint 'where {constraints.Name} : new()' requires";
        }

        foreach (var constraint in constraints.Types)
        {
            var required = constraint
                .Replace("{0}", facts.Target.Text)
                .Replace("{1}", facts.Key.Text);

            if (required != argument.Text && !argument.Implements.Contains(required))
            {
                return $"'{display}' does not satisfy the constraint 'where {constraints.Name} : {required.Replace("global::", "")}'";
            }
        }

        return null;
    }
}
