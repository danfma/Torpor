using System.Globalization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Torpor.Generators.Mapping.Reading;

namespace Torpor.Generators.Projections.Reading;

/// <summary>
/// The C# expression of an optional parameter's default value, which the generated projection
/// passes when the result has no column for the parameter: a call cannot leave an argument out
/// conditionally, so the default is written again from metadata.
/// </summary>
internal static class DefaultValueExpression
{
    /// <summary>The expression, or null for a parameter without a default.</summary>
    public static string? Of(IParameterSymbol parameter)
    {
        if (!parameter.IsOptional)
        {
            return null;
        }

        var type = TypeDisplay.Qualified(parameter.Type);

        // `default` of the parameter's own type: a null reference, a zeroed struct, or null for a
        // Nullable<T>. The `!` only silences a non-nullable reference parameter declared `= null!`.
        if (!parameter.HasExplicitDefaultValue || parameter.ExplicitDefaultValue is not { } value)
        {
            return $"default({type})!";
        }

        return $"({type})({Literal(value)})";
    }

    private static string Literal(object value) =>
        value switch
        {
            decimal number => number.ToString(CultureInfo.InvariantCulture) + "M",
            double number when double.IsNaN(number) => "double.NaN",
            double number when double.IsPositiveInfinity(number) => "double.PositiveInfinity",
            double number when double.IsNegativeInfinity(number) => "double.NegativeInfinity",
            float number when float.IsNaN(number) => "float.NaN",
            float number when float.IsPositiveInfinity(number) => "float.PositiveInfinity",
            float number when float.IsNegativeInfinity(number) => "float.NegativeInfinity",
            double number => number.ToString("R", CultureInfo.InvariantCulture) + "D",
            float number => number.ToString("R", CultureInfo.InvariantCulture) + "F",
            _ => SymbolDisplay.FormatPrimitive(
                value,
                quoteStrings: true,
                useHexadecimalNumbers: false
            ),
        };
}
