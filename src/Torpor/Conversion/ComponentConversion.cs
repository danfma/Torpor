using Torpor.Sql;

namespace Torpor.Conversion;

/// <summary>
/// The mark <c>MappingCatalog.AddComponent</c> leaves on a component type and on its nullable: a
/// multi-column value object has no single column to read or bind. The message names no columns,
/// because they differ per owner (<c>total_amount</c>, <c>unit_price_amount</c>).
/// </summary>
internal sealed class ComponentConversion<T> : RejectedConversion<T>
{
    public override string Registration => $"component {TypeNames.Of<T>()} (AddComponent)";

    protected override string Reason =>
        $"'{TypeNames.Of<T>()}' is a multi-column value object (a component of a mapping); use its members.";
}
