using Torpor.Generators.Emission;
using static Torpor.Generators.Mapping.GeneratedCodeNames;

namespace Torpor.Generators.Mapping.Emission;

/// <summary>
/// The expression that reads one column of the current row into its field type. Provisional: the
/// provider-specific read strategy is decided by ADR-0004.
/// </summary>
internal static class ColumnReadExpression
{
    public static string For(ColumnMap column, int ordinal, string table)
    {
        // Converters never receive NULL: NullHandling below decides NULL, and a converter only
        // runs for a non-NULL value.
        var value = column.Conversion is { } conversion
            ? Converted(conversion, ordinal)
            : $"reader.GetFieldValue<{column.ReadType}>({ordinal})";

        return column.NullHandling switch
        {
            // An explicit default(T?): a bare `default` would take the type of the other branch, so
            // a NULL DateTimeOffset? column would become 0001-01-01 instead of null.
            NullHandling.ReadAsNull =>
                $"reader.IsDBNull({ordinal}) ? default({column.FieldType}) : {value}",

            // A non-nullable reference type is the same runtime type as its nullable form, so
            // without this check NULL would surface as an obscure provider cast error.
            NullHandling.Reject =>
                $"reader.IsDBNull({ordinal}) ? throw {NullColumnError(column, table)} : {value}",

            _ => value,
        };
    }

    private static string Converted(ColumnConversion conversion, int ordinal)
    {
        var converter = $"{conversion.Converter}, {conversion.Domain}, {conversion.Provider}";
        var provided = $"reader.GetFieldValue<{conversion.Provider}>({ordinal})";

        return $"{FromProvider}<{converter}>({provided})";
    }

    private static string NullColumnError(ColumnMap column, string table)
    {
        var message =
            $"Column {column.ColumnName} of {table} is NULL but {column.Description} is not nullable";

        return $"new {GeneratedSyntax.InvalidOperationException}({GeneratedSyntax.Literal(message)})";
    }
}
