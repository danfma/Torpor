using System;

namespace Torpor.Spikes.AotAccess.Loading;

/// <summary>
/// Stand-in for the session: it creates one loader delegate per mapped reference and hands the
/// same instance to every hydrated entity, so hydration does not allocate a delegate per entity.
/// </summary>
internal sealed class RecordingLoader<T, TId>
    where T : class
{
    private readonly T _instance;

    public RecordingLoader(T instance)
    {
        _instance = instance;
        Load = LoadById;
    }

    public Func<TId, T> Load { get; }

    public int Loads { get; private set; }

    public TId? LastId { get; private set; }

    private T LoadById(TId id)
    {
        Loads++;
        LastId = id;

        return _instance;
    }
}
