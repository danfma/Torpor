using Torpor.Generators.Emission;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Mapping.Enums;

/// <summary>
/// An enum stored as a native database enum: the computed name is the label, and the value travels
/// with the database type, so a native SQL hole writes it as that type.
/// </summary>
internal sealed record NativeEnumStorage(
    string EnumType,
    string EnumDisplay,
    EquatableArray<EnumMemberMap> Members,
    string ConverterNamespace,
    string DatabaseType
) : LabeledEnumStorage(EnumType, EnumDisplay, Members, ConverterNamespace)
{
    public override string StorageKey => $"native:{KeyEscaped(DatabaseType)}:{LabelsKey}";

    protected override string KindWord => "AsNativeEnum";

    protected override string Description =>
        $"as the native enum <c>{XmlEscaped(DatabaseType)}</c>";

    public override string ConversionStatement() =>
        $"catalog.AddNativeEnumConversion<{EnumType}, {ConverterType}>({Literal(StorageKey)}, {Literal(DatabaseType)});";

    public override string ColumnStatement(MappedTable table, string column) =>
        ColumnRegistration(
            "NativeEnumColumn",
            $"{ColumnArguments(table, column, DatabaseType)}, {Labeled(Labels)}"
        );

    public override string? DatabaseTypeExpression => GeneratedSyntax.Literal(DatabaseType);

    public override string BindCall(string providerValue) =>
        $"sink.AddWithDatabaseType({providerValue}, {GeneratedSyntax.Literal(DatabaseType)})";

    public override string BindNullCall() =>
        $"sink.AddNullWithDatabaseType({GeneratedSyntax.Literal(DatabaseType)})";
}
