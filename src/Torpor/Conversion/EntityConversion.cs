using Torpor.Sql;

namespace Torpor.Conversion;

/// <summary>
/// The mark <c>MappingCatalog.Add</c> leaves on a mapped entity type: an entity is a whole row, not
/// one column, so it cannot be a parameter or a single-column result (ADR-0006, Decision 6). The
/// check costs the slot read every scalar and parameter already pays.
/// </summary>
internal sealed class EntityConversion<T> : RejectedConversion<T>
    where T : class
{
    public override string Registration => $"entity {TypeNames.Of<T>()} (Add)";

    protected override string Reason =>
        $"'{TypeNames.Of<T>()}' is a mapped entity, not a single value: read it with "
        + $"AddEntity<{typeof(T).Name}>(), and bind its identifier rather than the entity.";
}
