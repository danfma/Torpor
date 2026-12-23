using System;
using System.Collections.Generic;
using System.Linq;

namespace Torpor.Generators.Contexts.Queries;

/// <summary>The locals of a generated query body, which no parameter may be named as.</summary>
internal static class QueryLocals
{
    /// <summary>
    /// A local named <paramref name="name"/> after as many underscores as no parameter of the method
    /// starts with, followed by nothing else.
    /// </summary>
    public static string Of(string name, IEnumerable<QueryParameter> parameters)
    {
        var prefix = "__";

        while (
            parameters.Any(parameter =>
                parameter.Name.TrimStart('@').StartsWith(prefix, StringComparison.Ordinal)
            )
        )
        {
            prefix += "_";
        }

        return prefix + name;
    }
}
