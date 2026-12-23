using System.Collections.Generic;

namespace Torpor.Generators.Contexts.Queries.Translation;

/// <summary>What a function's call becomes over criteria.</summary>
internal enum FunctionKind
{
    /// <summary>A value that is compared: <c>Functions.Lower(…)</c>.</summary>
    Value,

    /// <summary>A condition by itself that criteria have: <c>Functions.StartsWith(…)</c>.</summary>
    Condition,

    /// <summary>A function the context declares, written by its name.</summary>
    Declared,
}

/// <summary>One function a query can call.</summary>
/// <param name="Name">The name as the query writes it.</param>
/// <param name="Parameters">The type of each argument; <see cref="FunctionTable.Same"/> for the first argument's own.</param>
/// <param name="Result">The type of the result, as <see cref="Parameters"/> writes types.</param>
/// <param name="Kind">What the call becomes.</param>
/// <param name="Factory">The method of <c>Functions</c>, or the declared name for <see cref="FunctionKind.Declared"/>.</param>
internal sealed record FunctionSignature(
    string Name,
    IReadOnlyList<string> Parameters,
    string Result,
    FunctionKind Kind,
    string Factory
);
