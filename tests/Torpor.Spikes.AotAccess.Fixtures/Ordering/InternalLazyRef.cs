namespace Torpor.Spikes.Ordering;

/// <summary>
/// The specification's original design (§2.3): an internal struct generated into each domain
/// assembly. Expected to be unreachable from the infrastructure assembly.
/// </summary>
internal struct InternalLazyRef<T>
    where T : class
{
    private T? _value;

    public readonly T? Value => _value;
}
