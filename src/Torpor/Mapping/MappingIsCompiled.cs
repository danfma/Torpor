using System;

namespace Torpor.Mapping;

internal static class MappingIsCompiled
{
    public static NotSupportedException Error() =>
        new(
            "Torpor mappings are compiled at build time by the Torpor generator and are never "
                + "executed. Use the generated persistence code instead."
        );
}
