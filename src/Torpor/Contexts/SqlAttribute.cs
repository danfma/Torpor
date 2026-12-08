using System;

namespace Torpor.Contexts;

/// <summary>
/// Declares the query of a partial repository method in native SQL with mapped-name placeholders
/// (<c>{Order}</c>, <c>{Order.Status}</c>, <c>{Order.*}</c>, <c>{Order o}</c>), checked and
/// expanded at compile time and run through <c>CreateSQLQuery</c> (design spike). Spike: not a
/// supported API.
/// </summary>
[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class SqlAttribute : Attribute
{
    /// <summary>Initializes a new instance of the <see cref="SqlAttribute"/> class.</summary>
    /// <param name="query">The SQL text; <c>:name</c> binds the method parameter <c>name</c>.</param>
    public SqlAttribute(string query) => Query = query;

    /// <summary>Gets the SQL text.</summary>
    public string Query { get; }
}
