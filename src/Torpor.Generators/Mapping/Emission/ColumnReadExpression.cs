namespace Torpor.Generators.Mapping.Emission;

/// <summary>
/// The expression that reads one column of the current row into its field type. Provisional: the
/// provider-specific read strategy is decided by ADR-0004.
/// </summary>
internal static class ColumnReadExpression
{
    public static string For(ColumnMap column, int ordinal)
    {
        // A converter is declared for the field's own type (nullability included).
        var value = column.Conversion is { } conversion
            ? Converted(column, conversion, ordinal)
            : $"reader.GetFieldValue<{column.ReadType}>({ordinal})";

        // An explicit default(T?): a bare `default` would take the type of the other branch, so a
        // NULL DateTimeOffset? column would become 0001-01-01 instead of null.
        return column.IsNullable
            ? $"reader.IsDBNull({ordinal}) ? default({column.FieldType}) : {value}"
            : value;
    }

    private static string Converted(ColumnMap column, ColumnConversion conversion, int ordinal)
    {
        var converter = $"{conversion.Converter}, {column.FieldType}, {conversion.Provider}";
        var provided = $"reader.GetFieldValue<{conversion.Provider}>({ordinal})";

        return $"FromProvider<{converter}>({provided})";
    }
}
