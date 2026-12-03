namespace Torpor.Spikes.Ordering;

public sealed class OrderLine
{
    public OrderLine(string product, int quantity)
    {
        Product = product;
        Quantity = quantity;
    }

    public string Product { get; }

    public int Quantity { get; }
}
