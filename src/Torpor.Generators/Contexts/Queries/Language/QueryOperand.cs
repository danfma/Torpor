using System.Linq;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts.Queries.Language;

/// <summary>One side of a comparison.</summary>
/// <param name="Text">The operand as written, for messages.</param>
/// <param name="Range">Where it is written.</param>
internal abstract record QueryOperand(string Text, TextRange Range);

/// <summary>A path through the range variable: <c>o.Total.Amount</c> holds <c>Total</c> and <c>Amount</c>.</summary>
internal sealed record MemberOperand(
    EquatableArray<QueryName> Members,
    string Text,
    TextRange Range
) : QueryOperand(Text, Range)
{
    /// <summary>The members, joined by a dot.</summary>
    public string Path => string.Join(".", Members.Select(member => member.Text));
}

/// <summary>
/// Names that are no path through the range variable, which the binder tells apart: a parameter by
/// its bare name, a constant of an enum (<c>OrderStatus.Placed</c>), or the range variable alone.
/// </summary>
internal sealed record NameOperand(EquatableArray<QueryName> Names, string Text, TextRange Range)
    : QueryOperand(Text, Range);

/// <summary>A <c>bool</c>, number or string literal, a number possibly negated.</summary>
/// <param name="Type">The literal's own C# type, by its keyword.</param>
/// <param name="Code">The literal as generated code writes it.</param>
/// <param name="Text">The literal as written, for messages.</param>
/// <param name="Range">Where it is written.</param>
internal sealed record LiteralOperand(string Type, string Code, string Text, TextRange Range)
    : QueryOperand(Text, Range);

/// <summary>The literal <c>null</c>.</summary>
internal sealed record NullOperand(string Text, TextRange Range) : QueryOperand(Text, Range);
