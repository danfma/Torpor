using System.Collections.Generic;
using System.Linq;

namespace Torpor.Generators.Contexts.Queries.Language;

/// <summary>
/// The one table of the functions a query can call (ADR-0023, Decision 9): the SQL-style built-ins,
/// the C# members that stand for some of them, and those a context declares. A test keeps
/// <c>QueryFunctions</c> in step with <see cref="SqlStyle"/>.
/// </summary>
internal static class FunctionTable
{
    /// <summary>The type of the first argument, whatever it is.</summary>
    public const string Same = "T";

    private const string Text = "string";

    private const string Boolean = "bool";

    public static readonly IReadOnlyList<FunctionSignature> SqlStyle =
    [
        Value("lower", "Lower", Text, Text),
        Value("upper", "Upper", Text, Text),
        Value("trim", "Trim", Text, Text),
        Value("length", "Length", "int", Text),
        Value("coalesce", "Coalesce", Same, Same, Same),
        Condition("starts_with", "StartsWith"),
        Condition("like", "Like"),
    ];

    /// <summary>The calls of C# on a <c>string</c> member; the first argument is the member.</summary>
    public static readonly IReadOnlyList<FunctionSignature> Members =
    [
        Value("ToLower", "Lower", Text, Text),
        Value("ToUpper", "Upper", Text, Text),
        Condition("StartsWith", "StartsWith"),
        Condition("EndsWith", "EndsWith"),
        Condition("Contains", "Contains"),
    ];

    /// <summary><c>a ?? b</c>, of a <c>string</c> member; C# converts other types in ways a query does not.</summary>
    public static readonly FunctionSignature Coalescing = Value(
        "??",
        "Coalesce",
        Same,
        Same,
        Same
    ) with
    {
        FirstMustBe = Text,
    };

    /// <summary>Whether C# calls a member so, with that many arguments besides the member.</summary>
    public static bool IsMember(string name, int arguments) =>
        Members.Any(function =>
            function.Name == name && function.Parameters.Count == arguments + 1
        );

    /// <summary>Whether the member C# calls so is a condition of criteria.</summary>
    public static bool IsMemberCondition(string name) =>
        Members.Any(function => function.Name == name && function.Kind == FunctionKind.Condition);

    public static bool IsBuiltInName(string name) =>
        SqlStyle.Any(function => function.Name == name);

    public static FunctionSignature Of(DeclaredFunction function) =>
        new(
            function.Name,
            function.Arguments.ToList(),
            function.Result,
            FunctionKind.Declared,
            null
        );

    private static FunctionSignature Value(
        string name,
        string factory,
        string result,
        params string[] parameters
    ) => new(name, parameters, result, FunctionKind.Value, factory);

    private static FunctionSignature Condition(string name, string factory) =>
        new(name, [Text, Text], Boolean, FunctionKind.Condition, factory);
}
