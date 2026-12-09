using System;
using Torpor.Generators.Tests.Contexts;

namespace Torpor.Generators.Tests.Mapping;

/// <summary>The trading order with an xmin version between its scalar and component columns.</summary>
internal static class CriteriaColumnSources
{
    public static string Domain =>
        ReplaceRequired(
            ContextSources.Domain,
            "private OrderNumber _number;",
            "private uint _rowVersion;\n            private OrderNumber _number;"
        );

    public static string Mappings =>
        ReplaceRequired(
            ContextSources.Mappings,
            "Field<string?>(\"_notes\");",
            "Field<string?>(\"_notes\");\n                Version<uint>(\"_rowVersion\").Column(\"xmin\").Generated(VersionGeneration.Always);"
        );

    private static string ReplaceRequired(string source, string original, string replacement)
    {
        if (!source.Contains(original, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Criteria fixture source no longer contains: {original}"
            );
        }

        return source.Replace(original, replacement, StringComparison.Ordinal);
    }
}
