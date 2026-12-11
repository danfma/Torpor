using System.Collections.Generic;

namespace Torpor.Generators.Contexts;

/// <summary>
/// What a query kind read of its own text and attribute, apart from what every query method has
/// (ADR-0023, Amendment 2, follow-up 21): a value-equal slot each kind's <c>Read</c> fills, so a
/// kind adds no nullable fields to <see cref="QueryMethod"/>.
/// </summary>
internal abstract record QuerySource
{
    /// <summary>
    /// The entities the query names in its text, as written (a simple name or a namespace-qualified
    /// one), which the context's selection must hold besides the entities it lists; none when the
    /// query names no entity.
    /// </summary>
    public virtual IReadOnlyList<string> EntityNames => [];
}
