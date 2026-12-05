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
        var add = $"sink.Add<{column.ProviderType}>";

        switch (column.NullHandling)
        {
            // Converters never receive null: the pattern unwraps the value before converting it.
            case NullHandling.ReadAsNull:
                var local = "value" + ordinal;

                code.Open($"if ({value} is {{ }} {local})");
                code.Line($"{add}({Provided(column, local)});");
                code.Close();
                code.Open("else");
                code.Line($"sink.AddNull<{column.ProviderType}>();");
                code.Close();

                break;

            // A non-nullable reference type can still hold null at run time; fail like hydration
            // does instead of handing null to the converter or the driver.
            case NullHandling.Reject:
                var checkedValue = $"{value} ?? throw {NullFieldError(column, table)}";

                code.Line($"{add}({Provided(column, checkedValue)});");

                break;

            default:
                code.Line($"{add}({Provided(column, value)});");

                break;
        }
    }

    private static string Provided(MappedColumn column, string value) =>
        column.Conversion is { } conversion
            ? $"{ToProvider}<{conversion.Converter}, {conversion.Domain}, {conversion.Provider}>({value})"
            : value;

    private static string NullFieldError(MappedColumn column, string table)
    {
        var message =
            $"Column {column.ColumnName} of {table} cannot be written: {column.Description} is null but not nullable";

        return $"new {GeneratedSyntax.InvalidOperationException}({GeneratedSyntax.Literal(message)})";
    }
}
