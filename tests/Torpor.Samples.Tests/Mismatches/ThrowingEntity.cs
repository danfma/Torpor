using System;

namespace Torpor.Samples.Tests.Mismatches;

/// <summary>
/// An entity whose private constructor throws, so <c>Verify()</c> must report the failure itself
/// instead of a missing constructor.
/// </summary>
public sealed class ThrowingEntity
{
    private readonly Guid _id;

    public ThrowingEntity(Guid id) => _id = id;

    private ThrowingEntity() => throw new InvalidOperationException("Hydration is not supported.");

    public Guid Id => _id;
}
