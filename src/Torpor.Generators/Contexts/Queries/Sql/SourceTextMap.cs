using Microsoft.CodeAnalysis.Text;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts.Queries.Sql;

/// <summary>
/// Where a position in the text of an attribute argument is in the source file (ADR-0023, Decision
/// 8, "Error locations"). A literal whose characters are written as they are (a plain literal, a
/// concatenation of them, a verbatim literal without <c>""</c>, a single-line raw literal) maps each
/// character; a diagnostic inside any other argument is located on the whole argument. Two maps are
/// equal only for the same syntax tree instance, as the anchors they hold are.
/// </summary>
internal sealed record SourceTextMap(SourceAnchor Whole, EquatableArray<TextSegment> Segments)
{
    /// <summary>Where the text from <paramref name="start"/> for <paramref name="length"/> characters is written; the whole argument when it is not written as it is.</summary>
    public SourceAnchor AnchorOf(int start, int length)
    {
        foreach (var segment in Segments)
        {
            if (start >= segment.TextStart && start + length <= segment.TextStart + segment.Length)
            {
                var offset = segment.SourceStart + (start - segment.TextStart);

                return new SourceAnchor(Whole.Tree, new TextSpan(offset, length));
            }
        }

        return Whole;
    }
}
