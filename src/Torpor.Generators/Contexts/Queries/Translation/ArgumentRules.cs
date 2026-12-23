using Torpor.Generators.Contexts.Queries.Language;

namespace Torpor.Generators.Contexts.Queries.Translation;

/// <summary>A value given to a function: a parameter, an enum constant or a literal.</summary>
internal sealed class ArgumentRules(
    ContextEntity entity,
    ConstantResolver constants,
    ValueResolver values
)
{
    public string? Named(ArgumentPosition position, NameOperand name, QueryBinding binding)
    {
        if (position.Same is { } same)
        {
            // Coalesce binds its fallback as the column binds its values, converter included.
            return values.Compared(name, same);
        }

        return values.Argument(name, position) is { } code ? Value(position, code) : null;
    }

    public string? Literal(ArgumentPosition position, LiteralOperand literal, QueryBinding binding)
    {
        if (position.Same is { } same)
        {
            return constants.Literal(literal, same.Column, same.Written);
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
        )
        {
            return Value(position, literal.Code);
        }

        binding.Stop(position.Mismatch(literal, literal.Type));

        return null;
    }

    private string Value(ArgumentPosition position, string code) =>
        $"{FunctionBinder.Functions}.Value<{entity.Type}, {position.Type}>({code})";
}
