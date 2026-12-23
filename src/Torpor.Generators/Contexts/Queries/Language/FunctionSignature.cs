using System.Collections.Generic;

namespace Torpor.Generators.Contexts.Queries.Language;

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
/// <param name="Factory">The method of <c>Functions</c>; <see langword="null"/> for a declared function, which is written by its name.</param>
/// <param name="FirstMustBe">The one type the first argument may have, where <see cref="Parameters"/> says any.</param>
/// <param name="HasRefusedTwin">
/// Whether a refused <c>[SqlFunction]</c> has the name and the number of arguments of the call, so
/// that an argument this signature cannot take may be meant for it.
/// </param>
internal sealed record FunctionSignature(
    string Name,
    IReadOnlyList<string> Parameters,
    string Result,
    FunctionKind Kind,
    string? Factory,
    string? FirstMustBe = null,
    bool HasRefusedTwin = false
)
{
    /// <summary>
    /// Whether a null goes through it: it does through a built-in, but not through
    /// <c>coalesce</c>, and a declared function says nothing.
    /// </summary>
    public bool PropagatesNull => Kind != FunctionKind.Declared && Result != FunctionTable.Same;
}
