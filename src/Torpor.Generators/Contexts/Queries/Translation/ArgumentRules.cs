using System;
using System.Globalization;
using Microsoft.CodeAnalysis.CSharp;
using Torpor.Generators.Contexts.Queries.Language;

namespace Torpor.Generators.Contexts.Queries.Translation;

/// <summary>A value given to a function: a parameter, an enum constant or a literal.</summary>
internal sealed class ArgumentRules(
    ContextEntity entity,
    ConstantResolver constants,
    ValueResolver values,
    QueryBinding binding
)
{
    private readonly CriteriaCalls _calls = new(entity);

    public string? Named(ArgumentPosition position, NameOperand name)
    {
        if (position.Same is { } same)
        {
            // Coalesce binds its fallback as the column binds its values, converter included.
            return values.Compared(name, same, isArgument: true);
        }

        return values.Argument(name, position) is { } code
            ? _calls.Value(position.Type, code)
            : null;
    }

    public string? Literal(ArgumentPosition position, LiteralOperand literal)
    {
        if (position.Same is { } same)
        {
            return constants.Literal(
                literal,
                same.Column,
                same.Written,
                "given as the fallback of"
            );
        }

        var isText = position.Type == "string";
        var isWhole = position.Type is "int" or "long" or "short" or "byte" or "sbyte" or "uint";

        if (!isText && !isWhole)
        {
            binding.Stop(
                QueryFinding.Of(
                    ContextDiagnostics.UnsupportedInQuery,
                    literal.Range,
                    $"the literal '{literal.Text}' as a '{ArgumentPosition.Display(position.Type)}'",
                    "; pass it as a parameter of the method"
                )
            );

            return null;
        }

        if (
            literal.Type == position.Type
            || NumericConversions.IsImplicit(literal.Type, position.Type)
            || Fits(literal, position.Type)
        )
        {
            return _calls.Value(position.Type, literal.Code);
        }

        binding.Stop(position.Mismatch(literal, literal.Type));

        return null;
    }

    /// <summary>C# converts an <c>int</c> constant to a smaller or unsigned type that holds it.</summary>
    private static bool Fits(LiteralOperand literal, string type)
    {
        if (literal.Type != "int")
        {
            return false;
        }

        var isNegated = literal.Code.StartsWith("-", StringComparison.Ordinal);
        var digits = isNegated ? literal.Code.Substring(1) : literal.Code;

        var magnitude = Convert.ToInt64(
            SyntaxFactory.ParseToken(digits).Value,
            CultureInfo.InvariantCulture
        );

        var value = isNegated ? -magnitude : magnitude;

        return type switch
        {
            "sbyte" => value is >= sbyte.MinValue and <= sbyte.MaxValue,
            "byte" => value is >= byte.MinValue and <= byte.MaxValue,
            "short" => value is >= short.MinValue and <= short.MaxValue,
            "uint" => value >= uint.MinValue,
            _ => false,
        };
    }
}
