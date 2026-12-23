using System;

namespace Torpor.Contexts;

/// <summary>
/// Declares a function of the database that <c>[Query]</c> methods of a context may call by its
/// name (ADR-0023, Decision 9). The generator checks every call against the declaration.
/// </summary>
/// <remarks>
/// The types are those of one column that need no converter, such as <c>string</c>, <c>int</c>,
/// <c>decimal</c>, <c>DateTimeOffset</c> or <c>Guid</c>. A function that returns <c>bool</c> is a
/// condition by itself. The name is written into the statement without quotes: PostgreSQL reads it
/// in lower case, so a function created under a quoted name cannot be declared. The build does not
/// check for reserved words: a call of a function named by one may fail when the query runs, or be
/// read as SQL's own construct. The attribute is read on a context only, a class with
/// <c>[Aggregate]</c>.
/// </remarks>
/// <param name="name">The function, as <c>identifier</c> or <c>schema.identifier</c>.</param>
/// <param name="result">The type the function returns.</param>
/// <param name="arguments">The types of its arguments, in order.</param>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class SqlFunctionAttribute(string name, Type result, params Type[] arguments)
    : Attribute
{
    /// <summary>The function as it is written in the query and in SQL.</summary>
    public string Name { get; } = name;

    /// <summary>The type the function returns.</summary>
    public Type Result { get; } = result;

    /// <summary>The types of the function's arguments, in order.</summary>
    public Type[] Arguments { get; } = arguments;
}
