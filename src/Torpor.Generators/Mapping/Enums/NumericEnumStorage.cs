using System.Globalization;
using System.Linq;
using Torpor.Generators.Emission;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Mapping.Enums;

/// <summary>
/// An enum stored as its integer, whatever the integer is checked against: the converter casts, and
/// refuses a value the enum does not declare in either direction (unknown values are never tolerated).
/// </summary>
internal abstract record NumericEnumStorage(
    string EnumType,
    string EnumDisplay,
    EquatableArray<EnumMemberMap> Members,
    string ConverterNamespace,
    string NumberType
) : EnumStorage(EnumType, EnumDisplay, Members, ConverterNamespace)
{
    private static readonly System.Collections.Generic.Dictionary<string, string> Keys = new()
    {
        ["short"] = "int16",
        ["int"] = "int32",
        ["long"] = "int64",
    };

    public sealed override string ProviderType => NumberType;

    /// <summary>The distinct declared values, ascending.</summary>
    public long[] DeclaredValues =>
        [.. Members.Select(member => member.Value).Distinct().OrderBy(v => v)];

    /// <summary>The bitwise OR of every declared value.</summary>
    public long Mask => Members.Aggregate(0L, (mask, member) => mask | member.Value);

    /// <summary><c>int16</c>, <c>int32</c> or <c>int64</c>: the provider type in a storage key.</summary>
    protected string NumberKey => Keys[NumberType];

    /// <summary>The expression that tells whether <paramref name="value"/> is a value the enum declares.</summary>
    protected abstract string IsDeclaredExpression(string value);

    /// <summary>What the error says about an undeclared value: <c>is not a value of X</c>, or the bits it has.</summary>
    protected abstract string UndeclaredPhrase(string enumName);

    protected sealed override void WriteConversions(CodeWriter code)
    {
        var enumName = Interpolated(EnumDisplay);

        code.Line("/// <inheritdoc />");
        code.Open($"public static {NumberType} ToProvider({EnumType} value)");
        code.Line($"var provider = ({NumberType})value;");
        code.Line();

        code.Line(
            $"return IsDeclared(provider) ? provider : throw {Failure($"{{provider}} {UndeclaredPhrase(enumName)}")};"
        );

        code.Close();
        code.Line();
        code.Line("/// <inheritdoc />");
        code.Line($"public static {EnumType} FromProvider({NumberType} value) =>");

        code.Line(
            $"    IsDeclared(value) ? ({EnumType})value : throw {Failure($"{{value}} {UndeclaredPhrase(enumName)}")};"
        );

        code.Line();

        code.Line(
            "/// <summary>Reads a stored value, naming the column and the table when it is not a declared one.</summary>"
        );

        code.Open(
            $"public static {EnumType} FromProviderOrThrow({NumberType} value, string column, string table)"
        );

        code.Open("if (IsDeclared(value))");
        code.Line($"return ({EnumType})value;");
        code.Close();
        code.Line();

        code.Line(
            $"throw {Failure($"Column {{column}} of {{table}} holds {{value}}, which {UndeclaredPhrase(enumName)}")};"
        );

        code.Close();
        code.Line();
        code.Line($"private static bool IsDeclared({NumberType} value) =>");
        code.Line($"    {IsDeclaredExpression("value")};");
    }

    protected static string Numbers(System.Collections.Generic.IEnumerable<long> values) =>
        string.Join(", ", values.Select(value => value.ToString(CultureInfo.InvariantCulture)));
}
