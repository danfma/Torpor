using System;

namespace Torpor.Contexts;

/// <summary>
/// Declares a repository query written in C#'s query grammar (ADR-0023, Decision 8). The generator
/// reads the text at build time and implements the partial method with the criteria calls a user
/// would write over the entity's columns; nothing is parsed or filtered at run time.
/// </summary>
/// <remarks>
/// <para>
/// The text is <c>from o in Orders where … orderby … select o</c>: the source is a repository
/// property of the context and must be the repository's own, any number of <c>where</c> clauses
/// are joined by AND, and each value is a parameter of the method, by its bare name. A
/// <c>CancellationToken</c> and an <c>Association&lt;TEntity&gt;</c>, which is fetched, are not
/// values.
/// </para>
/// <para>
/// A query follows SQL's three-valued logic, as criteria do: a test that C# would pass for a null
/// is reported as TORP0230. Anything the grammar does not cover is a build error that says what
/// to write instead.
/// </para>
/// </remarks>
/// <param name="query">The query expression.</param>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
public sealed class QueryAttribute(string query) : Attribute
{
    /// <summary>The query expression as written.</summary>
    public string Query { get; } = query;
}
