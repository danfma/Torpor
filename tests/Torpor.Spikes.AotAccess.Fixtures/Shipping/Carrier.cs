namespace Torpor.Spikes.Shipping;

public sealed class Carrier
{
    public Carrier(string name) => Name = name;

    public string Name { get; }
}
