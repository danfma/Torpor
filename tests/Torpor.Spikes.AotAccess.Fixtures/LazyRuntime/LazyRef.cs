using System;

namespace Torpor.Spikes.LazyRuntime;

/// <summary>
/// Option C stand-in: a lazy reference shipped once by a tiny runtime package that every domain
/// assembly references. The domain only reads it; the infrastructure writes its private fields
/// through <c>[UnsafeAccessor]</c>, so there is no public mutation API.
/// </summary>
public struct LazyRef<T, TId>
    where T : class
{
    private T? _value;
    private TId _id;

    // A BCL delegate, not a Torpor port: the session caches one per mapped reference, so hydration
    // does not allocate it per entity.
    private Func<TId, T>? _loader;

    /// <summary>Foreign-key value, readable without loading the reference.</summary>
    public readonly TId Id => _id;

    /// <summary>Loads on first access through the session's loader, then caches the instance.</summary>
    public T? Value
    {
        get
        {
            if (_value is null && _loader is not null)
            {
                _value = _loader(_id);
                _loader = null;
            }

            return _value;
        }
    }
}
