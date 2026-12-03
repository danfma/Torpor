namespace Torpor.Spikes.Invoicing;

/// <summary>Option A: internal per-assembly struct, exposed to the infrastructure via InternalsVisibleTo.</summary>
internal struct LazyRef<T>
    where T : class
{
    private T? _value;
    private bool _isLoaded;

    internal readonly T? Value => _value;

    internal readonly bool IsLoaded => _isLoaded;
}
