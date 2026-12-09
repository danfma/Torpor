// Torpor writes these fields through generated accessors; the analyzers cannot see that.
#pragma warning disable IDE0044, CA1859, CS0649

using System;

namespace Torpor.Npgsql.Scenarios.OwnerGuards;

/// <summary>An entry of a tally, unique per person within its tally.</summary>
public sealed class TallyEntry
{
    private readonly Guid _id;
    private int _person;

    public TallyEntry(Guid id, int person)
    {
        _id = id;
        _person = person;
    }

    private TallyEntry() { }

    public Guid Id => _id;
}
