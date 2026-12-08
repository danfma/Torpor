using System;
using System.Collections.Generic;

namespace Torpor.Generators.Contexts.Binding;

/// <summary>
/// The implicit numeric conversions of C# (the closed table of the language specification), by
/// the keyword of each type, as generated code names it. A query's parameter is checked by name
/// because a query text has no semantic model (ADR-0023, Decision 4); the generated call is then
/// converted by the compiler itself.
/// </summary>
internal static class NumericConversions
{
    private static readonly Dictionary<string, string[]> Targets = new(StringComparer.Ordinal)
    {
        ["sbyte"] = ["short", "int", "nint", "long", "float", "double", "decimal"],
        ["byte"] =
        [
            "short",
            "ushort",
            "int",
            "uint",
            "nint",
            "nuint",
            "long",
            "ulong",
            "float",
            "double",
            "decimal",
        ],
        ["short"] = ["int", "nint", "long", "float", "double", "decimal"],
        ["ushort"] =
        [
            "int",
            "uint",
            "nint",
            "nuint",
            "long",
            "ulong",
            "float",
            "double",
            "decimal",
        ],
        ["int"] = ["nint", "long", "float", "double", "decimal"],
        ["uint"] = ["nuint", "long", "ulong", "float", "double", "decimal"],
        ["nint"] = ["long", "float", "double", "decimal"],
        ["nuint"] = ["ulong", "float", "double", "decimal"],
        ["long"] = ["float", "double", "decimal"],
        ["ulong"] = ["float", "double", "decimal"],
        ["char"] =
        [
            "ushort",
            "int",
            "uint",
            "nint",
            "nuint",
            "long",
            "ulong",
            "float",
            "double",
            "decimal",
        ],
        ["float"] = ["double"],
    };

    /// <summary>Whether a value of type <paramref name="from"/> converts implicitly to <paramref name="to"/>.</summary>
    public static bool IsImplicit(string from, string to) =>
        Targets.TryGetValue(from, out var targets) && Array.IndexOf(targets, to) >= 0;
}
