namespace Torpor.Spikes.Invoicing;

public sealed class Payer
{
    public Payer(string name) => Name = name;

    public string Name { get; }
}
