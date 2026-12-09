using Torpor.Generators.Tests.Contexts;

namespace Torpor.Generators.Tests.Mapping;

/// <summary>The trading order with an xmin version between its scalar and component columns.</summary>
internal static class CriteriaColumnSources
{
    public static string Domain =>
        ContextSources.Domain.Replace(
            "private OrderNumber _number;",
            "private uint _rowVersion;\n            private OrderNumber _number;"
        );

    public static string Mappings =>
        ContextSources.Mappings.Replace(
            "Field<string?>(\"_notes\");",
            "Field<string?>(\"_notes\");\n                Version<uint>(\"_rowVersion\").Column(\"xmin\").Generated(VersionGeneration.Always);"
        );
}
