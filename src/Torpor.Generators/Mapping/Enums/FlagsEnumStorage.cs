using System.Globalization;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Mapping.Enums;

/// <summary>A <c>[Flags]</c> enum stored as its integer: any combination of the declared bits is accepted.</summary>
internal sealed record FlagsEnumStorage(
    string EnumType,
    string EnumDisplay,
    EquatableArray<EnumMemberMap> Members,
    string ConverterNamespace,
    string NumberType
) : NumericEnumStorage(EnumType, EnumDisplay, Members, ConverterNamespace, NumberType)
{
    public override string StorageKey =>
        $"{NumberKey}:flags:{Mask.ToString(CultureInfo.InvariantCulture)}";

    protected override string KindWord => "AsInteger";

    protected override string Description => "as the integer of its flags";

    protected override bool Accepts(long value) => (value & ~Mask) == 0;

    protected override string IsDeclaredExpression(string value) =>
        $"({value} & ~{Parenthesized(Number(Mask, NumberType))}) == 0";

    protected override string UndeclaredPhrase(string enumName) =>
        $"has bits {enumName} does not declare";

    public override string ConversionStatement() =>
        $"catalog.AddEnumConversion<{EnumType}, {NumberType}, {ConverterType}>({Literal(StorageKey)});";

    public override string ColumnStatement(MappedTable table, string column) =>
        ColumnRegistration(
            "FlagsEnumColumn",
            $"{ColumnArguments(table, column, EnumConstraintName.For(table.Name, column))}, {Number(Mask, NumberType)}"
        );

    private static string Parenthesized(string number) =>
        number.StartsWith("-", System.StringComparison.Ordinal) ? $"({number})" : number;
}
