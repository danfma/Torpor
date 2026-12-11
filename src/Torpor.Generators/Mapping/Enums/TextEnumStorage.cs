using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Mapping.Enums;

/// <summary>An enum stored as text: the computed name of the member.</summary>
internal sealed record TextEnumStorage(
    string EnumType,
    string EnumDisplay,
    EquatableArray<EnumMemberMap> Members,
    string ConverterNamespace
) : LabeledEnumStorage(EnumType, EnumDisplay, Members, ConverterNamespace)
{
    public override string StorageKey => "string:" + LabelsKey;

    protected override string KindWord => "AsString";

    protected override string Description => "as text";

    public override string ConversionStatement() =>
        $"catalog.AddEnumConversion<{EnumType}, string, {ConverterType}>({Literal(StorageKey)});";

    public override string ColumnStatement(MappedTable table, string column) =>
        ColumnRegistration(
            "TextEnumColumn",
            $"{ColumnArguments(table, column, EnumConstraintName.For(table.Name, column))}, {Labeled(Labels)}"
        );
}
