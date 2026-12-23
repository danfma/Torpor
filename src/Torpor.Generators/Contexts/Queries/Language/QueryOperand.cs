using System.Linq;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts.Queries.Language;

/// <summary>One side of a comparison.</summary>
/// <param name="Text">The operand as written, for messages.</param>
/// <param name="Range">Where it is written.</param>
internal abstract record QueryOperand(string Text, TextRange Range)
{
    /// <summary>Whether the value depends on the row: a member, or a function of one.</summary>
    public virtual bool ReadsTheRow => false;
}

/// <summary>A path through the range variable: <c>o.Total.Amount</c> holds <c>Total</c> and <c>Amount</c>.</summary>
internal sealed record MemberOperand(
    EquatableArray<QueryName> Members,
    string Text,
    TextRange Range
) : QueryOperand(Text, Range)
{
    public override bool ReadsTheRow => true;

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

/// <summary>How a call is written.</summary>
internal enum CallForm
{
    /// <summary><c>name(…)</c> or <c>schema.name(…)</c>.</summary>
    Function,

    /// <summary><c>o.Member.Name(…)</c>, where the first argument is what the call is made on.</summary>
    Member,

    /// <summary><c>a ?? b</c>.</summary>
    Coalescing,
}

/// <summary>A call of a function.</summary>
/// <param name="Form">How the call is written.</param>
/// <param name="Name">The name as written, with its schema for a qualified one.</param>
/// <param name="NameRange">Where the name is written.</param>
/// <param name="Otherwise">
/// What a qualified name is refused as when it names no function: a call of C# on something.
/// </param>
/// <param name="Arguments">What the function takes; for a member call, the receiver is the first.</param>
/// <param name="Text">The call as written, for messages.</param>
/// <param name="Range">Where it is written.</param>
internal sealed record CallOperand(
    CallForm Form,
    string Name,
    TextRange NameRange,
    EquatableArray<QueryOperand> Arguments,
    QueryFinding? Otherwise,
    string Text,
    TextRange Range
) : QueryOperand(Text, Range)
{
    public override bool ReadsTheRow => Arguments.Any(argument => argument.ReadsTheRow);
}
