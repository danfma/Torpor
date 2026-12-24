using System;
using Torpor.Sessions.Collections;

namespace Torpor.Tests.Sessions.Fakes;

internal sealed class InspectionLoaders(CollectionLoader<object> loader) : ICollectionLoaders
{
    public int HoldsCalls { get; private set; }

    public CollectionLoader<TChild> Collection<TChild>(int index)
        where TChild : class => (CollectionLoader<TChild>)(object)loader;

    public bool Holds(int index, object candidate)
    {
        HoldsCalls++;

        return ReferenceEquals(loader, candidate);
    }

    public bool HoldsManyToMany(int index, object candidate) => false;

    public CollectionLoader<TTarget> ManyToMany<TTarget>(int index)
        where TTarget : class => throw new NotSupportedException();
}
