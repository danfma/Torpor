// Torpor writes these fields through generated accessors; the analyzers cannot see that.
#pragma warning disable IDE0044, CA1859, CS0649

using System;

namespace Torpor.Npgsql.Scenarios.OwnerGuards;

/// <summary>A line of a tally's audit trail, which never moves the tally's version.</summary>
public sealed class TallyAudit
{
    private readonly Guid _id;
    private string _note;

    public TallyAudit(Guid id, string note)
    {
        _id = id;
        _note = note;
    }

    private TallyAudit() => _note = "";

    public Guid Id => _id;
}
