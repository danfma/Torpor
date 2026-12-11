using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts.Queries.Sql;

/// <summary>
/// What the <c>[Sql]</c> kind reads of a method (ADR-0023, Decisions 4 and 6): the text of the
/// attribute, scanned into its parts, where each part is in the source file, the entity refresh
/// the attribute asks for (as the number of the enum's member, which the generator cannot name),
/// whether it reads its entities read-only (ADR-0032, Decision 1) and what reading the return type
/// as a class to project rows into found.
/// </summary>
internal sealed record SqlSource(
    string Text,
    EquatableArray<SqlPart> Parts,
    SourceTextMap Map,
    SqlRefresh Refresh,
    bool ReadOnly,
    DtoReading Dto
) : QuerySource
{
    /// <summary>
    /// The entities the placeholders may name, as written: a placeholder's entity, or the first name
    /// of a dotted one and the whole of it. The selection holds the mapped entities of these names.
    /// </summary>
    public override IReadOnlyList<string> EntityNames =>
        Parts
            .OfType<SqlPlaceholder>()
            .SelectMany(placeholder =>
                PlaceholderReader.NamesIn(PlaceholderReader.Read(placeholder.Body))
            )
            .Distinct()
            .ToList();
}
