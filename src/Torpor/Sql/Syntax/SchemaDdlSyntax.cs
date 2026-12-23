using System;

namespace Torpor.Sql.Syntax;

/// <summary>The capability-interface dispatch of the schema DDL nodes.</summary>
internal static class SchemaDdlSyntax
{
    public static ISchemaDdlDialect RequireDialect(SqlTextWriter writer, string nodeName)
    {
        ArgumentNullException.ThrowIfNull(writer);

        return writer.Dialect as ISchemaDdlDialect
            ?? throw new NotSupportedException(
                $"{writer.Dialect.GetType().Name} does not implement {nameof(ISchemaDdlDialect)} and cannot render {nodeName}."
            );
    }
}
