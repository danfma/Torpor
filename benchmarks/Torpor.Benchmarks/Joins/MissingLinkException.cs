using System;

namespace Torpor.Benchmarks.Joins;

/// <summary>A hand-written delete found a link already gone; it names the owner of the first one.</summary>
internal sealed class MissingLinkException(int owner)
    : Exception($"A link of owner {owner} was already gone.")
{
    public int Owner { get; } = owner;
}
