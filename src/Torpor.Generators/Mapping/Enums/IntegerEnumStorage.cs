using System.Globalization;
using System.Linq;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Mapping.Enums;

/// <summary>A plain enum stored as its integer: the declared values are the accepted ones.</summary>
internal sealed record IntegerEnumStorage(
    string EnumType,
    string EnumDisplay,
    EquatableArray<EnumMemberMap> Members,
    string ConverterNamespace,
    string NumberType
) : NumericEnumStorage(EnumType, EnumDisplay, Members, ConverterNamespace, NumberType)
{
    public override string StorageKey =>
        $"{NumberKey}:{string.Join(",", DeclaredValues.Select(value => value.ToString(CultureInfo.InvariantCulture)))}";

    protected override string KindWord => "AsInteger";

    protected override string Description => "as an integer";

    protected override bool Accepts(long value) => DeclaredValues.Contains(value);

    protected override string IsDeclaredExpression(string value) =>
        $"{value} is {string.Join(" or ", DeclaredValues.Select(declared => Number(declared, NumberType)))}";

    protected override string UndeclaredPhrase(string enumName) => $"is not a value of {enumName}";

    public override string ConversionStatement() =>
        $"catalog.AddEnumConversion<{EnumType}, {NumberType}, {ConverterType}>({Literal(StorageKey)});";

    public override string ColumnStatement(MappedTable table, string column) =>
        ColumnRegistration(
            "NumericEnumColumn",
            $"{ColumnArguments(table, column, EnumConstraintName.For(table.Name, column))}, {Numbers(DeclaredValues)}"
        );
}
