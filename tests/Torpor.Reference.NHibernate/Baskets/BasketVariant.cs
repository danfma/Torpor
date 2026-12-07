namespace Torpor.NHibernateReference.Baskets;

/// <summary>
/// One mapping of the basket's collection: the tables it owns (so variants never clash), whether the
/// collection is the inverse side, its cascade style and whether the item maps its own reference.
/// </summary>
/// <param name="Name">The name, which prefixes the two tables.</param>
/// <param name="Inverse">The collection is the inverse side: the item's reference owns the key.</param>
/// <param name="Cascade">The NHibernate cascade style of the collection.</param>
/// <param name="ItemMapsBasket">The item maps its reference to the basket (a bidirectional relationship).</param>
public sealed record BasketVariant(string Name, bool Inverse, string Cascade, bool ItemMapsBasket)
{
    /// <summary>The inverse side with <c>cascade="all"</c>.</summary>
    public static BasketVariant InverseAll { get; } = new("inv_all", true, "all", true);

    /// <summary>The inverse side with <c>cascade="all-delete-orphan"</c>.</summary>
    public static BasketVariant InverseOrphan { get; } =
        new("inv_orphan", true, "all-delete-orphan", true);

    /// <summary>The inverse side with <c>cascade="none"</c>.</summary>
    public static BasketVariant InverseNone { get; } = new("inv_none", true, "none", true);

    /// <summary>The collection owns the key (not inverse), the item maps no reference, <c>cascade="all"</c>.</summary>
    public static BasketVariant OwnerAll { get; } = new("own_all", false, "all", false);

    /// <summary>Gets the table of the baskets.</summary>
    public string BasketTable => $"{Name}_baskets";

    /// <summary>Gets the table of the items.</summary>
    public string ItemTable => $"{Name}_items";
}
