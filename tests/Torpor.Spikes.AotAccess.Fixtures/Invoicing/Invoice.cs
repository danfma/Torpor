namespace Torpor.Spikes.Invoicing;

public sealed class Invoice
{
    private LazyRef<Payer> _payer;

    private Invoice() { }

    public Payer? Payer => _payer.Value;
}
