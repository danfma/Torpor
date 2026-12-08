using System;

namespace Torpor.Contexts;

/// <summary>
/// Declares the query of a partial repository method as a C# query expression in a string
/// (<c>from o in Orders where o.Status == status orderby o.PlacedAt descending select o</c>),
/// parsed with Roslyn and translated to a criteria query at compile time (design spike). The method
/// parameters are referenced by their bare names, as a lambda would capture them. Spike: not a
/// supported API.
/// </summary>
[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class QueryAttribute : Attribute
{
    /// <summary>Initializes a new instance of the <see cref="QueryAttribute"/> class.</summary>
    /// <param name="query">The query expression; its range source is a repository property of the context.</param>
    public QueryAttribute(string query) => Query = query;

    /// <summary>Gets the query expression.</summary>
    public string Query { get; }
}
