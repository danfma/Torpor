namespace Torpor.Spikes.SharedKernel;

/// <summary>
/// Generic base class in a separate assembly: hydration must write private fields declared here
/// while holding a derived entity.
/// </summary>
public abstract class AggregateRoot<TId>
    where TId : struct
{
    private TId _id;
    private int _version;

    // Hydration of a derived entity runs this through the derived private constructor.
    protected AggregateRoot() { }

    protected AggregateRoot(TId id) => _id = id;

    public TId Id => _id;

    public int Version => _version;
}
