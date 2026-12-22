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

/// <summary>A name that does not start at the range variable: a parameter of the method, by its bare name.</summary>
internal sealed record ValueOperand(EquatableArray<QueryName> Names, string Text, TextRange Range)
    : QueryOperand(Text, Range);

/// <summary>The literal <c>null</c>.</summary>
internal sealed record NullOperand(string Text, TextRange Range) : QueryOperand(Text, Range);
