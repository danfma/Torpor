using Microsoft.CodeAnalysis.Text;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts.Queries;

/// <summary>
/// Where a position in the text of an attribute argument is in the source file (ADR-0023, Decision
/// 8, "Error locations"). The characters of a literal, or of a concatenation of literals, are
/// mapped one by one, escapes and the trimmed lines of a multi-line raw literal included. A
/// diagnostic inside any other argument (a constant, <c>nameof</c>) is located on the whole
/// argument. Two maps are equal only for the same syntax tree instance, as the anchors they hold are.
/// </summary>
internal sealed record SourceTextMap(SourceAnchor Whole, EquatableArray<TextSegment> Segments)
{
    /// <summary>
    /// Where the text from <paramref name="start"/> for <paramref name="length"/> characters is
    /// written; the whole argument when either end is not mapped.
    /// </summary>
    public SourceAnchor AnchorOf(int start, int length)
    {
        var last = start + length - 1;
        TextSegment? first = null;
        TextSegment? end = null;

        foreach (var segment in Segments)
        {
            first ??= segment.Holds(start) ? segment : null;
            end ??= segment.Holds(last) ? segment : null;
        }

        if (first is null || end is null)
        {
            return Whole;
        }

        var from = first.SourceStartOf(start);

        return new SourceAnchor(Whole.Tree, TextSpan.FromBounds(from, end.SourceEndOf(last)));
    }
}
