using Torpor.Sql.Syntax;

namespace Torpor.Sql.Schema;

/// <summary>
/// The type a script gives a column (ADR-0040, Decision 3): the type the mapping names, else the
/// default of the dialect for the type exchanged with the driver.
/// </summary>
internal static class ColumnTypeChoice
{
    /// <summary>The type, or <see langword="null"/> when there is none.</summary>
    public static ColumnType? For(ISchemaDdlDialect dialect, ColumnDefinition definition)
    {
        if (definition.DatabaseType is { } named)
        {
            return NamedColumnType.Of(named);
        }

        return dialect.DefaultTypeOf(definition.ProviderType) is { } text
            ? TextColumnType.Of(text)
            : null;
    }

    /// <summary>The name of that type, or <see langword="null"/> when there is none.</summary>
    public static ColumnTypeName? NameOf(ISchemaDdlDialect dialect, ColumnDefinition definition) =>
        For(dialect, definition) switch
        {
            NamedColumnType named => new ColumnTypeName(named.Name.ToString(), IsNamed: true),
            TextColumnType text => new ColumnTypeName(text.Text, IsNamed: false),
            _ => null,
        };
}
