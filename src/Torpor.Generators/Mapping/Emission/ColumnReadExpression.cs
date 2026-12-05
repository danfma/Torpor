using Torpor.Generators.Emission;
using static Torpor.Generators.Mapping.GeneratedCodeNames;

namespace Torpor.Generators.Mapping.Emission;

/// <summary>
/// Reads one column of the current row into its field type (ADR-0004, Decision 2): a typed getter
/// where <c>DbDataReader</c> has one, <c>GetFieldValue&lt;T&gt;</c> elsewhere, and the converter on
/// top. The reader ordinal comes from the column map parameter (ADR-0006, Decision 8), so the same
/// code reads a statement Torpor rendered and a result matched by name. The map is indexed once per
/// column, into a local, so a NULL check and the read that follows it do not index it twice.
/// </summary>
internal static class ColumnReadExpression
{
    /// <summary>
    /// Writes the statement that resolves the column's reader ordinal into its local
    /// (<c>var ordinal3 = columns[3];</c>), and returns the expression that reads the column
    /// through that local. One call does both, so the expression can never precede its local.
    /// </summary>
    public static string WriteOrdinalAndRead(
        CodeWriter code,
        MappedColumn column,
        int shapeOrdinal,
        string table
    )
    {
        var ordinal = OrdinalLocal(shapeOrdinal);

        code.Line($"var {ordinal} = {ColumnsParameter}[{shapeOrdinal}];");

        // Converters never receive NULL: NullHandling below decides NULL, and a converter only
        // runs for a non-NULL value.
        var provided = Provided(column, ordinal);

        var value = column.Conversion is { } conversion
            ? $"{FromProvider}<{conversion.Converter}, {conversion.Domain}, {conversion.Provider}>({provided})"
            : provided;

        return column.NullHandling switch
        {
            // An explicit default(T?): a bare `default` would take the type of the other branch, so
            // a NULL DateTimeOffset? column would become 0001-01-01 instead of null.
            NullHandling.ReadAsNull =>
                $"{ReaderParameter}.IsDBNull({ordinal}) ? default({column.FieldType}) : {value}",

            // A non-nullable reference type is the same runtime type as its nullable form, so
            // without this check NULL would surface as an obscure provider cast error.
            NullHandling.Reject =>
                $"{ReaderParameter}.IsDBNull({ordinal}) ? throw {NullColumnError(column, table)} : {value}",

            _ => value,
        };
    }

    /// <summary>The provider value: a typed getter never boxes, whatever the provider.</summary>
    private static string Provided(MappedColumn column, string ordinal) =>
        GetterMethod(column.Getter) is { } getter
            ? $"{ReaderParameter}.{getter}({ordinal})"
            : $"{ReaderParameter}.GetFieldValue<{column.ProviderType}>({ordinal})";

    private static string OrdinalLocal(int shapeOrdinal) => OrdinalLocalPrefix + shapeOrdinal;

    private static string? GetterMethod(TypedGetter getter) =>
        getter switch
        {
            TypedGetter.Boolean => "GetBoolean",
            TypedGetter.Byte => "GetByte",
            TypedGetter.Int16 => "GetInt16",
            TypedGetter.Int32 => "GetInt32",
            TypedGetter.Int64 => "GetInt64",
            TypedGetter.Float => "GetFloat",
            TypedGetter.Double => "GetDouble",
            TypedGetter.Decimal => "GetDecimal",
            TypedGetter.Char => "GetChar",
            TypedGetter.String => "GetString",
            TypedGetter.Guid => "GetGuid",
            TypedGetter.DateTime => "GetDateTime",
            _ => null,
        };

    private static string NullColumnError(MappedColumn column, string table)
    {
        var message =
            $"Column {column.ColumnName} of {table} is NULL but {column.Description} is not nullable";

        return $"new {GeneratedSyntax.InvalidOperationException}({GeneratedSyntax.Literal(message)})";
    }
}
