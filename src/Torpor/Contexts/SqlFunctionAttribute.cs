using System;

namespace Torpor.Contexts;

/// <summary>
/// Declares a database function that <c>[Query]</c> may call by name, with its argument and return
/// types, checked at compile time (design spike). The spike runs only text functions of one text
/// column (<c>upper(o.Name)</c>). Spike: not a supported API.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class SqlFunctionAttribute : Attribute
{
    /// <summary>Initializes a new instance of the <see cref="SqlFunctionAttribute"/> class.</summary>
    /// <param name="name">The function's SQL name.</param>
    /// <param name="returns">The type it returns.</param>
    /// <param name="parameters">The types of its arguments, in order.</param>
    public SqlFunctionAttribute(string name, Type returns, params Type[] parameters)
    {
        Name = name;
        Returns = returns;
        Parameters = parameters;
    }

    /// <summary>Gets the function's SQL name.</summary>
    public string Name { get; }

    /// <summary>Gets the type it returns.</summary>
    public Type Returns { get; }

    /// <summary>Gets the types of its arguments.</summary>
    public Type[] Parameters { get; }
}
