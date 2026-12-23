using System;
using System.Collections.Generic;
using System.Linq;

namespace Torpor.Generators.Contexts.Queries;

/// <summary>The locals of a generated query body, which no parameter may be named as.</summary>
internal static class QueryLocals
{
    /// <summary>
    /// <paramref name="name"/> behind as many underscores as no parameter's name starts with: the
    /// copy of the collection parameter of that name, or a local of another name.
    /// </summary>
    public static string Of(string name, IEnumerable<QueryParameter> parameters)
    {
        var prefix = "__";

        while (
            parameters.Any(parameter => parameter.Name.StartsWith(prefix, StringComparison.Ordinal))
        )
        {
            prefix += "_";
        }

        return prefix + name;
    }

    /// <summary>The local of the one row, which no copy of a collection is named as.</summary>
    public static string OfTheRow(IReadOnlyCollection<QueryParameter> parameters)
    {
        var name = "row";

        while (parameters.Any(parameter => parameter.Name == name))
        {
            name += "_";
        }

        return Of(name, parameters);
    }
}
