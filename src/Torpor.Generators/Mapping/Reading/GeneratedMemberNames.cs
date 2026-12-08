using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp;

namespace Torpor.Generators.Mapping.Reading;

/// <summary>
/// Which member names the generated code can use: each mapped member becomes a snapshot property,
/// a constructor parameter and an accessor method, and each component field one more accessor, so
/// every accessor name must be a valid, non-keyword identifier outside
/// <see cref="GeneratedCodeNames.ReservedMemberNames"/>.
/// </summary>
internal sealed class GeneratedMemberNames(string typeStem)
{
    private readonly ImmutableHashSet<string> _reserved = GeneratedCodeNames.ReservedMemberNames(
        typeStem
    );

    /// <summary>
    /// Whether the generated code can use <paramref name="name"/>. A name of underscores only is
    /// rejected too: it names nothing and would give a column named after underscores.
    /// </summary>
    public bool Accepts(string name) =>
        SyntaxFacts.IsValidIdentifier(name)
        && SyntaxFacts.GetKeywordKind(name) == SyntaxKind.None
        && name.Any(character => character != '_')
        && !_reserved.Contains(name);

    /// <summary>A collection also becomes a member of the generated association container.</summary>
    public bool AcceptsCollection(string name) =>
        Accepts(name) && name != GeneratedCodeNames.AssociationsTypeOf(typeStem);

    /// <summary>
    /// <c>_placedAt</c> → <c>PlacedAt</c>; an auto-property backing field
    /// (<c>&lt;Version&gt;k__BackingField</c>) gives its property name (<c>Version</c>). A name of
    /// underscores only stays as it is, for <see cref="Accepts"/> to reject.
    /// </summary>
    public static string Of(string fieldName)
    {
        if (BackingFields.PropertyOf(fieldName) is { } property)
        {
            return property;
        }

        var trimmed = fieldName.TrimStart('_');

        return trimmed.Length == 0
            ? fieldName
            : char.ToUpperInvariant(trimmed[0]) + trimmed.Substring(1);
    }
}
