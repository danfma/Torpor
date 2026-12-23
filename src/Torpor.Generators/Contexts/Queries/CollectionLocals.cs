using System;
using System.Collections.Generic;
using System.Linq;

namespace Torpor.Generators.Contexts.Queries;

/// <summary>The locals a query reads its collections into, which are no arrays.</summary>
internal static class CollectionLocals
{
    /// <summary>
    /// The local that holds the elements of a collection that is no array: its name after as many
    /// underscores as no parameter of the method starts with.
    /// </summary>
    public static string Of(QueryParameter values, IEnumerable<QueryParameter> parameters)
    {
        var prefix = "__";

        while (
            parameters.Any(parameter => parameter.Name.StartsWith(prefix, StringComparison.Ordinal))
        )
        {
            prefix += "_";
        }

        return prefix + values.Name;
    }
}
