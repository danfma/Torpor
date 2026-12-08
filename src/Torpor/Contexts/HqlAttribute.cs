using System;

namespace Torpor.Contexts;

/// <summary>
/// Declares the query of a partial repository method in a small subset of HQL, translated to a
/// criteria query at compile time (design spike). Spike: not a supported API.
/// </summary>
[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class HqlAttribute : Attribute
{
    /// <summary>Initializes a new instance of the <see cref="HqlAttribute"/> class.</summary>
    /// <param name="query">The HQL text; <c>:name</c> binds the method parameter <c>name</c>.</param>
    public HqlAttribute(string query) => Query = query;

    /// <summary>Gets the HQL text.</summary>
    public string Query { get; }
}
