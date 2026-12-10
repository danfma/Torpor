// Torpor writes these fields through generated accessors; the analyzers cannot see that.
#pragma warning disable IDE0044, CA1859, CS0649

using System;

namespace Torpor.Npgsql.Scenarios.OwnerGuards;

/// <summary>
/// An entity that references a zone by a plain key field, which the flush order does not know: it may
/// point at a row inserted in the same flush because every insert precedes every update (ADR-0007).
/// </summary>
public sealed class Locker
{
    private readonly Guid _id;
    private string _label;
    private Guid? _zoneId;

    public Locker(Guid id, string label)
    {
        _id = id;
        _label = label;
    }

    private Locker() => _label = "";

    public Guid Id => _id;

    public void MoveTo(Zone zone) => _zoneId = zone.Id;
}
