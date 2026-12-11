using Torpor.Generators.Emission;
using static Torpor.Generators.Mapping.GeneratedCodeNames;

namespace Torpor.Generators.Mapping.Emission;

/// <summary>
/// The statements that bind one column as a parameter (ADR-0004, Decision 3): the value goes through
/// the converter into <c>ParameterSink.Add&lt;TProvider&gt;</c>, and NULL into
/// <c>AddNull&lt;TProvider&gt;</c>, so nothing boxes before the driver.
/// </summary>
internal static class ColumnBinding
{
    /// <summary>
    /// Writes the binding of <paramref name="value"/>, an expression of the field type;
    /// <paramref name="ordinal"/> names its pattern local and <paramref name="table"/> the table in
    /// null-value errors.
    /// </summary>
    public static void Write(
        CodeWriter code,
        MappedColumn column,
        string value,
        int ordinal,
        string table
    )
    {
        switch (column.NullHandling)
        {
            // Converters never receive null: the pattern unwraps the value before converting it.
            case NullHandling.ReadAsNull:
                var local = "value" + ordinal;

                code.Open($"if ({value} is {{ }} {local})");
                code.Line(Add(column, Provided(column, local)));
                code.Close();
                code.Open("else");
                code.Line(AddNull(column));
                code.Close();

                break;

            // A non-nullable reference type can still hold null at run time; fail like hydration
            // does instead of handing null to the converter or the driver.
            case NullHandling.Reject:
                var checkedValue = $"{value} ?? throw {NullFieldError(column, table)}";

                code.Line(Add(column, Provided(column, checkedValue)));

                break;

            default:
                code.Line(Add(column, Provided(column, value)));

                break;
        }
    }

    /// <summary>
    /// The statement that binds <paramref name="provided"/>: a JSON document is serialized text that
    /// names its database type (ADR-0027, Decision 4), any other value goes in as its provider type.
    /// </summary>
    private static string Add(MappedColumn column, string provided) =>
        column.Jsonb is not null
            ? $"sink.AddWithDatabaseType({provided}, {TorporRuntime.JsonbDatabaseType});"
            : $"sink.Add<{column.ProviderType}>({provided});";

    private static string AddNull(MappedColumn column) =>
        column.Jsonb is not null
            ? $"sink.AddNullWithDatabaseType({TorporRuntime.JsonbDatabaseType});"
            : $"sink.AddNull<{column.ProviderType}>();";

    private static string Provided(MappedColumn column, string value) =>
        column.Jsonb is { } storage
            ? $"{TorporRuntime.JsonbDocuments}.Serialize({value}, {storage.Metadata})"
        : column.Conversion is { } conversion
            ? $"{ToProvider}<{conversion.Converter}, {conversion.Domain}, {conversion.Provider}>({value})"
        : value;

    private static string NullFieldError(MappedColumn column, string table)
    {
        var message =
            $"Column {column.ColumnName} of {table} cannot be written: {column.Description} is null but not nullable";

        return $"new {GeneratedSyntax.InvalidOperationException}({GeneratedSyntax.Literal(message)})";
    }
}
