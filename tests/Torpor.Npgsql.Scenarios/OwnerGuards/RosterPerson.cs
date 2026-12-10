// Torpor writes these fields through generated accessors; the analyzers cannot see that.
#pragma warning disable IDE0044, CA1859, CS0649

using System;

namespace Torpor.Npgsql.Scenarios.OwnerGuards;

/// <summary>A member of a roster's staff, unique per person within its roster.</summary>
public sealed class RosterPerson
{
    private readonly Guid _id;
    private int _person;

    public RosterPerson(Guid id, int person)
    {
        _id = id;
        _person = person;
    }

    private RosterPerson() { }

    public Guid Id => _id;
}
