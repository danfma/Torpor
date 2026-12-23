using System;
using System.Globalization;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Torpor.Generators.Contexts.Queries.Language;

namespace Torpor.Generators.Contexts.Queries.Translation;

/// <summary>
/// The constants a column compares with (ADR-0023, Open question 6): a constant of the column's own
/// enum type, and a <c>bool</c>, number or string literal of exactly the column's type. A value
/// object takes neither. A constant that gives <see langword="null"/> has left its finding in the
/// binding.
/// </summary>
internal sealed class ConstantResolver(QueryBinding binding)
{
    public string? EnumConstant(
        NameOperand value,
        ContextColumn column,
        string variable,
        string method
    )
    {
        var constant = value.Names[value.Names.Count - 1].Text;

        var constants = column.EnumMembers!.Value;

        if (constants.FirstOrDefault(member => member.Name == constant) is { } found)
        {
            // By value: whatever attribute the constant carries stays out of the generated file.
            return $"({column.ComparedType})({found.Value}) /* {found.Name} */";
        }

        binding.Refuse(
            QueryFinding.Of(
                ContextDiagnostics.UnknownQueryName,
                value.Range,
                value.Text,
                variable,
                method,
                $"; '{column.ComparedTypeDisplay}' has the constants: {string.Join(", ", constants.Select(member => member.Written()))}"
            )
        );

        return null;
    }

    public string? Literal(
        LiteralOperand literal,
        ContextColumn column,
        string written,
        string relation = "compared with"
    )
    {
        if (!column.IsEnum && literal.Type == column.ComparedType)
        {
            return literal.Code;
        }

        binding.Stop(
            QueryFinding.Of(
                ContextDiagnostics.UnsupportedInQuery,
                literal.Range,
                $"the {literal.Type} literal '{literal.Text}' {relation} '{written}' of type '{column.ComparedTypeDisplay}'",
                "; " + InsteadOf(literal, column)
            )
        );

        return null;
    }

    private static string InsteadOf(LiteralOperand literal, ContextColumn column)
    {
        if (column.EnumMembers is { Count: > 0 } constants)
        {
            return $"write a constant of the enum, such as '{column.ShortTypeName}.{constants[0].Written()}'";
        }

        return Respelled(literal, column.ComparedType) is { } respelled
            ? $"write '{respelled}'"
            : $"pass it as a parameter of type '{column.ComparedTypeDisplay}'";
    }

    /// <summary>
    /// The same number as a literal of the column's type, when a suffix says it. A hexadecimal or
    /// binary number takes no suffix of a fraction: <c>f</c> and <c>d</c> are hexadecimal digits.
    /// </summary>
    private static string? Respelled(LiteralOperand literal, string column)
    {
        var suffix = (literal.Type, column) switch
        {
            ("int" or "double", "decimal") => "m",
            ("int" or "double", "float") => "f",
            ("int", "double") => "d",
            ("int", "long") => "L",
            ("int", "ulong") => "UL",
            ("int", "uint") => "U",
            ("uint", "long") => "L",
            ("uint" or "long", "ulong") => "UL",
            ("uint" or "long" or "ulong", "decimal") => "m",
            _ => null,
        };

        var digits = literal.Code.TrimStart('-');

        var isInAnotherBase =
            digits.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            || digits.StartsWith("0b", StringComparison.OrdinalIgnoreCase);

        // A minus sign gives an unsigned literal another type, which no unsigned column takes.
        var negatesUnsigned =
            literal.Code.StartsWith("-", StringComparison.Ordinal) && suffix is "U" or "UL";

        if (suffix is null || negatesUnsigned || (isInAnotherBase && suffix is "m" or "f" or "d"))
        {
            return null;
        }

        // A suffix the number already has is replaced, never added to.
        var number = literal.Type switch
        {
            "double" => literal.Code.TrimEnd('d', 'D'),
            "uint" or "long" or "ulong" => literal.Code.TrimEnd('u', 'U', 'l', 'L'),
            _ => literal.Code,
        };

        var respelled = number + suffix;

        // A number too large for the type does not lex.
        var token = SyntaxFactory.ParseToken(respelled.TrimStart('-'));

        return
            !token.ContainsDiagnostics
            && IsSameNumber(SyntaxFactory.ParseToken(digits).Value, token.Value)
            ? respelled
            : null;
    }

    /// <summary>
    /// A whole number must come back exact. A fraction may be rounded, but not to zero.
    /// </summary>
    private static bool IsSameNumber(object? written, object? respelled)
    {
        var before = Convert.ToDouble(written, CultureInfo.InvariantCulture);
        var after = Convert.ToDouble(respelled, CultureInfo.InvariantCulture);

        return written is double && before % 1 != 0 ? after != 0 : before == after;
    }

    /// <summary>
    /// Whether a name is written as a constant of the column's enum: <c>OrderStatus.Placed</c>,
    /// however much of the type's namespace comes before it.
    /// </summary>
    public static bool NamesTheEnumOf(NameOperand value, ContextColumn column)
    {
        if (!column.IsEnum || value.Names.Count < 2)
        {
            return false;
        }

        var type = column
            .ComparedTypeDisplay.Split('.')
            .Select(segment => segment.TrimStart('@'))
            .ToList();

        var written = value.Names.Take(value.Names.Count - 1).Select(name => name.Text).ToList();

        return written.Count <= type.Count
            && written.SequenceEqual(type.Skip(type.Count - written.Count));
    }
}
