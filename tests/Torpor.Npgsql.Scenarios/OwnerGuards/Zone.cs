// Torpor writes these fields through generated accessors; the analyzers cannot see that.
#pragma warning disable IDE0044, CA1859, CS0649

using System;

namespace Torpor.Npgsql.Scenarios.OwnerGuards;

/// <summary>A row that a locker points at by a key mapped as a plain field.</summary>
public sealed class Zone
{
    private readonly Guid _id;
    private string _name;

    public Zone(Guid id, string name)
    {
        _id = id;
        _name = name;
    }

    private Zone() => _name = "";

    public Guid Id => _id;
}
