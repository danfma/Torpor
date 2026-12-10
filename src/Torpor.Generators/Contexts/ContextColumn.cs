namespace Torpor.Generators.Contexts;

/// <summary>
/// One member of an entity's <c>&lt;Stem&gt;Columns</c>: its name there (<c>Status</c>,
/// <c>CustomerId</c>, <c>TotalAmount</c>), the type its values have, as generated code names it,
/// and whether it can be compared: a database-generated version has no descriptor (ADR-0016).
/// </summary>
internal sealed record ContextColumn(string Name, string ValueType, bool IsComparable)
{
    private const string GlobalPrefix = "global::";

    /// <summary>The type a value compared with the column has: the column's, without its nullability.</summary>
    public string ComparedType => ValueType.TrimEnd('?');

    /// <summary>The compared type as messages name it: <c>Shop.OrderStatus</c>, <c>decimal</c>.</summary>
    public string ComparedTypeDisplay => ComparedType.Replace(GlobalPrefix, "");
}
