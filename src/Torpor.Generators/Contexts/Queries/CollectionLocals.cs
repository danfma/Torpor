using System.Collections.Generic;
using System.Linq;

namespace Torpor.Generators.Contexts.Queries;

/// <summary>The locals a query reads its collections into, which are no arrays.</summary>
internal static class CollectionLocals
{
    /// <summary>
    /// The local that holds the elements of a collection that is no array: a name that no
    /// parameter has, nor the local of another.
    /// </summary>
    public static string Of(QueryParameter values, IReadOnlyList<QueryParameter> parameters)
    {
        var name = "__" + values.Name;
        var local = name;

        for (
            var suffix = 1;
            parameters.Any(other =>
                other.Name == local || other != values && "__" + other.Name == local
            );
            suffix++
        )
        {
            local = $"{name}_{suffix}";
        }

        return local;
    }
}
