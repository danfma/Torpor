using System;
using Torpor.Mapping;

namespace Torpor.Samples.Tests.Mismatches;

/// <summary>Matches every field of <see cref="ThrowingEntity"/>; only its constructor fails.</summary>
public sealed class ThrowingEntityMapping : ClassMapping<ThrowingEntity>
{
    public ThrowingEntityMapping()
    {
        Table("throwing_entities");
        Id<Guid>("_id");
    }
}
