namespace Ordering.Domain.Orders.Reading;

/// <summary>
/// What an order list shows: a read model filled from native SQL, not a tracked entity. It
/// references nothing of Torpor; the generator writes its reader where a repository's <c>[Sql]</c>
/// method returns it (or where <c>Transformers.AliasToBean&lt;OrderSummary&gt;()</c> is called).
/// </summary>
/// <param name="Number">The order number, a value object read through its converter.</param>
/// <param name="Status">The status, read through its converter.</param>
/// <param name="Notes">The notes, when the order has any.</param>
/// <param name="TotalAmount">The amount of the order's total.</param>
public sealed record OrderSummary(
    OrderNumber Number,
    OrderStatus Status,
    string? Notes,
    decimal TotalAmount
);
